#!/usr/bin/env python3
"""Complete staged BG-11 live checks with process-only credentials and synthetic facts."""
import argparse
import base64
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timedelta, timezone
import getpass
import hashlib
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

ROOT = Path(__file__).resolve().parents[1]
PROJECT = "fnnuwjviishndhkpuhyq"
AUTH = f"https://{PROJECT}.supabase.co"
HOST = "aws-0-ap-southeast-2.pooler.supabase.com"
USER = f"budgee_api.{PROJECT}"
CERT = ROOT / "database/certificates/supabase-prod-ca-2021.crt"
TABLES = ("wallets", "income_events", "debts", "obligations", "payments", "audit_events", "mutation_receipts")
LISTS = ("/income-events", "/debts", "/obligations", "/payments")
HTTP = urllib.request.build_opener(urllib.request.ProxyHandler({}))


class CheckFailed(Exception):
    pass


def require(condition, label):
    if not condition:
        raise CheckFailed(label)


def uid(value):
    return str(uuid.UUID(str(value)))


def decode(segment):
    return json.loads(base64.urlsafe_b64decode(segment + "=" * (-len(segment) % 4)))


def curl_quote(value):
    # curl config strings have their own escaping rules. Keep all private fields
    # on stdin, including headers, rather than exposing them in process arguments.
    return '"' + value.replace('\\', '\\\\').replace('"', '\\"').replace('\r', '\\r').replace('\n', '\\n').replace('\t', '\\t') + '"'


def provider_request(url, headers, payload, method):
    require(url.startswith(AUTH + "/"), "Unexpected provider origin; no request was sent.")
    config = ["url = " + curl_quote(url), "request = " + curl_quote(method)]
    for name, value in headers.items():
        require(not any(c in name + value for c in "\r\n"), "Invalid provider request header.")
        config.append("header = " + curl_quote(name + ": " + value))
    if payload is not None:
        config.append("data-binary = " + curl_quote(payload.decode()))
    try:
        # Use the system curl trust store: Python.org macOS installations may
        # have no CA bundle. Verification stays enabled; redirects stay disabled.
        result = subprocess.run(["curl", "--disable", "--silent", "--show-error", "--noproxy", "*", "--proto", "=https",
                                 "--connect-timeout", "10", "--max-time", "30", "--write-out", "\n%{http_code}", "--config", "-"],
                                input="\n".join(config) + "\n", capture_output=True, text=True, timeout=35)
    except (OSError, subprocess.SubprocessError):
        raise CheckFailed("Supabase HTTPS could not complete; check network access and curl availability.") from None
    if result.returncode in (51, 58, 60, 77, 83, 90, 91):
        raise CheckFailed("Supabase HTTPS certificate verification failed; repair the system trust store before retrying.")
    require(result.returncode == 0, "Supabase HTTPS could not connect; check network access to Staging-Budgee.")
    try:
        raw, code = result.stdout.rsplit("\n", 1)
        return int(code), json.loads(raw) if raw else None, {}
    except ValueError:
        raise CheckFailed("Supabase returned an unexpected response; private response content was suppressed.") from None


def provider_preflight():
    code, body, _ = request(AUTH + "/auth/v1/.well-known/jwks.json")
    require(code == 200 and isinstance(body, dict) and isinstance(body.get("keys"), list) and bool(body["keys"]),
            "Supabase signing-key discovery is unavailable; check the project's asymmetric signing-key settings.")


def request(url, headers=None, body=None, method="GET"):
    payload = json.dumps(body).encode() if body is not None else None
    sent = dict(headers or {})
    if payload is not None:
        sent["Content-Type"] = "application/json"
    if urllib.parse.urlsplit(url).scheme == "https":
        return provider_request(url, sent, payload, method)
    try:
        response = HTTP.open(urllib.request.Request(url, data=payload, headers=sent, method=method), timeout=30)
    except urllib.error.HTTPError as error:
        response = error
    except (OSError, TimeoutError, urllib.error.URLError):
        raise CheckFailed("The local validation API could not connect; check that its process is still running.") from None
    with response:
        raw = response.read()
        try:
            parsed = json.loads(raw) if raw else None
        except ValueError:
            raise CheckFailed("An endpoint returned an unexpected response; private response content was suppressed.") from None
        return response.code, parsed, dict(response.headers)


def validate_session(session, expected_user=None):
    require(isinstance(session, dict) and isinstance(session.get("access_token"), str), "App sign-in did not return an access token. Check the app-user password and email confirmation.")
    token = session["access_token"]
    try:
        header, claims = [decode(part) for part in token.split(".")[:2]]
        user = uid(claims["sub"])
        session_id = uid(claims["session_id"])
    except (KeyError, ValueError, TypeError):
        raise CheckFailed("The provider did not return valid registered-session claims.") from None
    require(user != str(uuid.UUID(int=0)) and session_id != str(uuid.UUID(int=0)), "Provider UUID claims must be nonempty.")
    require(header.get("alg") in ("ES256", "RS256") and isinstance(header.get("kid"), str), "Provider signing key must be asymmetric and have a key ID.")
    require(claims.get("iss") == AUTH + "/auth/v1" and claims.get("aud") == "authenticated" and claims.get("role") == "authenticated" and claims.get("is_anonymous") is False,
            "Provider issuer/audience/registered-user claims do not match Staging-Budgee.")
    require(isinstance(claims.get("exp"), int) and claims["exp"] > time.time(), "Provider returned an expired or invalid token lifetime.")
    require(expected_user is None or user == expected_user, "Refreshed session changed users.")
    return {"token": token, "refresh": session.get("refresh_token"), "user": user, "kid": header["kid"], "algorithm": header["alg"], "expires": claims["exp"]}


def sign_in(email, password, publishable):
    code, body, _ = request(AUTH + "/auth/v1/token?grant_type=password", {"apikey": publishable}, {"email": email, "password": password}, "POST")
    require(code == 200, "App-user sign-in failed. Use the disposable Budgee user's password, not a dashboard/database password.")
    require(bool(body.get("user", {}).get("email_confirmed_at")), "The disposable app user must have a confirmed email.")
    return validate_session(body)


def refresh(session, publishable):
    require(isinstance(session.get("refresh"), str), "The provider did not return a refresh token.")
    code, body, _ = request(AUTH + "/auth/v1/token?grant_type=refresh_token", {"apikey": publishable}, {"refresh_token": session["refresh"]}, "POST")
    require(code == 200, "Provider session refresh failed; no token or provider response was printed.")
    return validate_session(body, session["user"])


class Logs:
    def __init__(self):
        self.lines = []
        self.lock = threading.Lock()

    def consume(self, stream):
        for line in stream:
            with self.lock:
                self.lines.append(line)

    def text(self):
        with self.lock:
            return "".join(self.lines)


class Database:
    def __init__(self, password):
        self.password = password
        self.connection = f"host={HOST} port=5432 dbname=postgres user={USER} sslmode=verify-full sslrootcert='{CERT}' connect_timeout=10"

    def execute(self, sql, connection=None, password=None):
        env = {k: v for k, v in os.environ.items() if not k.startswith("PG")}
        env["PGPASSWORD"] = self.password if password is None else password
        try:
            return subprocess.run(["psql", connection or self.connection, "--no-psqlrc", "--no-password", "--quiet", "--tuples-only", "--no-align", "--set", "ON_ERROR_STOP=1"],
                                  input=sql, env=env, capture_output=True, text=True, timeout=40)
        except (OSError, subprocess.SubprocessError):
            raise CheckFailed("A protected database probe failed or timed out; credentials were suppressed.") from None
        finally:
            env.clear()

    def read(self, user, expression):
        sql = f"BEGIN READ ONLY; SELECT set_config('budgee.user_id','{uid(user)}',true); SELECT {expression}; ROLLBACK;"
        result = self.execute(sql)
        require(result.returncode == 0, "Restricted-role read probe failed; database details were suppressed.")
        try:
            return json.loads(result.stdout.strip().splitlines()[-1])
        except (ValueError, IndexError):
            raise CheckFailed("Restricted-role probe returned unexpected evidence.") from None

    def facts(self, user, key, payment=None):
        payment_id = uid(payment) if payment else str(uuid.UUID(int=0))
        return self.read(user, f"json_build_object('receipts',(SELECT count(*) FROM budgee.mutation_receipts WHERE \"Key\"='{uid(key)}'), 'payments',(SELECT count(*) FROM budgee.payments WHERE \"Id\"='{payment_id}'), 'audits',(SELECT count(*) FROM budgee.audit_events WHERE \"Action\"='PaymentConfirmed' AND \"EntityId\"='{payment_id}'))")


class Validation:
    def __init__(self, origin, database, report_path, source):
        self.origin = origin
        self.database = database
        self.path = report_path
        self.marker = "BG11-" + str(uuid.uuid4())
        self.secrets = []
        self.report = {"ticket": "BG-11", "project_ref": PROJECT, "source_revision": source, "started_at": datetime.now(timezone.utc).isoformat(),
                       "result": "INCOMPLETE", "checks": {}, "dataset": "only new synthetic facts in operator-selected disposable test accounts; existing records retained"}
        self.save()

    def save(self):
        self.path.parent.mkdir(exist_ok=True, parents=True)
        # Only status/counts/durations and known synthetic identifiers are saved, never sessions or snapshots.
        self.path.write_text(json.dumps(self.report, indent=2) + "\n")

    def passed(self, name, details=None):
        self.report["checks"][name] = {"result": "PASS", **(details or {})}
        self.save()
        print("PASS:", name.replace("_", " "), flush=True)

    def api(self, session, path, method="GET", body=None, key=None):
        headers = {"Authorization": "Bearer " + session["token"]} if session else {}
        if method != "GET":
            headers["Idempotency-Key"] = uid(key or uuid.uuid4())
        code, parsed, returned = request(self.origin + "/api/v1" + path, headers, body, method)
        require(returned.get("Cache-Control") == "no-store" and returned.get("X-Request-Id"), "A financial response lacked no-store or a request ID.")
        return code, parsed, returned

    def ok(self, session, path, method="GET", body=None, key=None):
        code, parsed, _ = self.api(session, path, method, body, key)
        require(code == 200, f"Financial check failed (HTTP {code}) at {path.split('/')[1]}; private input/output was suppressed.")
        return parsed

    def snapshot(self, session):
        return {path: self.ok(session, path) for path in ("/me", *LISTS)}

    def setup_wallet(self, session):
        code, wallet, _ = self.api(session, "/me")
        if code == 404:
            for path in LISTS:
                require(self.ok(session, path) == [], "An account without a wallet has existing financial records; nothing was created.")
            self.ok(session, "/me", "POST", {"availableMinor": 0, "bufferMinor": 0, "plannedSavingsMinor": 0})
        else:
            require(code == 200, f"Wallet read returned HTTP {code}; this is not an existing-wallet refusal.")
            require(wallet.get("userId") == session["user"] and wallet.get("currency") == "PHP" and wallet.get("timezone") == "Asia/Manila", "Disposable wallet ownership/preferences do not match the verified user.")
        return self.snapshot(session)

    def create_fixture(self, session, alias):
        due = (datetime.now(timezone(timedelta(hours=8))).date() + timedelta(days=1)).isoformat()
        name = self.marker + "-" + alias
        income = self.ok(session, "/income-sources", "POST", {"name": name + "-income", "amountMinor": 2000, "firstOn": due, "frequency": "Once"})["id"]
        debt = self.ok(session, "/debts", "POST", {"name": name + "-debt", "balanceMinor": 1000, "minimumMinor": 1000, "annualRateBps": 0, "dueOn": due})["id"]
        self.ok(session, "/expenses", "POST", {"name": name + "-expense", "amountMinor": 1000, "firstOn": due, "frequency": "Once", "essential": True, "userId": str(uuid.uuid4())})
        incomes = self.ok(session, "/income-events")
        items = self.ok(session, "/obligations")
        fixture = {"income": next(i["id"] for i in incomes if i["sourceId"] == income), "debt": debt,
                   "debt_obligation": next(i["id"] for i in items if i.get("debtId") == debt),
                   "expense": next(i["id"] for i in items if i["name"] == name + "-expense")}
        require(all(i["userId"] == session["user"] for i in (*incomes, *items)), "A list exposed another user's records.")
        return fixture

    def authentication(self, sessions):
        routes = [("GET", p) for p in ("/me", *LISTS, "/plans/current")]
        identifier = str(uuid.uuid4())
        routes += [("POST", p) for p in ("/me", "/income-sources", "/debts", "/expenses", f"/income-events/{identifier}/confirm", f"/obligations/{identifier}/pay")]
        routes += [("PUT", f"/obligations/{identifier}/reservation")]
        for method, path in routes:
            require(self.api(None, path, method, {} if method != "GET" else None)[0] == 401, "A financial route accepted an anonymous request.")
        for session in sessions:
            header, payload, signature = session["token"].split(".")
            damaged = bytearray(base64.urlsafe_b64decode(signature + "=" * (-len(signature) % 4)))
            damaged[0] ^= 1
            altered = header + "." + payload + "." + base64.urlsafe_b64encode(damaged).decode().rstrip("=")
            require(self.api({"token": altered}, "/me")[0] == 401, "A tampered provider signature was accepted.")
            for field, value in (("kid", "bg11-unknown-key"), ("alg", "HS256")):
                value_header = decode(header); value_header[field] = value
                encoded = base64.urlsafe_b64encode(json.dumps(value_header).encode()).decode().rstrip("=")
                require(self.api({"token": encoded + "." + payload + "." + signature}, "/me")[0] == 401, "An untrusted key/algorithm was accepted.")
        self.passed("real_registered_sessions_and_authentication", {"algorithms": [s["algorithm"] for s in sessions], "anonymous_routes_checked": len(routes)})

    def isolation(self, sessions, fixtures):
        before = [self.snapshot(s) for s in sessions]
        for index, session in enumerate(sessions):
            foreign = fixtures[1-index]
            for identifier in (foreign["expense"], foreign["debt_obligation"]):
                for suffix, method in (("pay", "POST"), ("reservation", "PUT")):
                    key = str(uuid.uuid4())
                    code, body, _ = self.api(session, f"/obligations/{identifier}/{suffix}", method, {"amountMinor": 1}, key)
                    require(code == 404 and body.get("error", {}).get("code") == "NOT_FOUND", "Cross-user obligation write was not safely denied.")
                    require(self.database.facts(session["user"], key)["receipts"] == 0, "A denied write retained a receipt.")
            require(self.api(session, f"/income-events/{foreign['income']}/confirm", "POST", {})[0] == 404, "Foreign income confirmation was not denied.")
            plan = self.ok(session, "/plans/current")
            require(not any(line["id"] in foreign.values() for line in plan["timeline"]), "A forecast exposed foreign fixtures.")
        require(before == [self.snapshot(s) for s in sessions], "Denied cross-user operations changed financial records.")
        def read(index):
            records = self.ok(sessions[index % 2], LISTS[index % len(LISTS)])
            require(all(r["userId"] == sessions[index % 2]["user"] for r in records), "Concurrent pooled requests leaked another user.")
        with ThreadPoolExecutor(max_workers=8) as pool:
            list(pool.map(read, range(16)))
        self.passed("all_reads_cross_tenant_identifiers_and_concurrent_pool_requests")

    def payment_checks(self, session, fixture, baseline_cash):
        def concurrent(path, amounts, key=None):
            with ThreadPoolExecutor(max_workers=2) as pool:
                return list(pool.map(lambda amount: self.api(session, path, "POST", {"amountMinor": amount}, key), amounts))
        income_key = str(uuid.uuid4())
        income_path = f"/income-events/{fixture['income']}/confirm"
        with ThreadPoolExecutor(max_workers=2) as pool:
            results = list(pool.map(lambda _: self.api(session, income_path, "POST", {}, income_key), range(2)))
        require(all(r[0] == 200 for r in results), "Concurrent income retries failed.")
        require(self.ok(session, "/me")["availableMinor"] == baseline_cash + 2000, "Income retries changed cash more than once.")
        path = f"/obligations/{fixture['expense']}/pay"
        self.ok(session, f"/obligations/{fixture['expense']}/reservation", "PUT", {"amountMinor": 100})
        key = str(uuid.uuid4()); results = concurrent(path, (100, 100), key)
        require(all(r[0] == 200 for r in results) and results[0][1]["id"] == results[1][1]["id"], "Identical payment retries did not return one result.")
        payment = results[0][1]["id"]
        require(self.database.facts(session["user"], key, payment) == {"receipts": 1, "payments": 1, "audits": 1}, "A duplicate payment retained more than one financial fact.")
        require(self.ok(session, "/me")["availableMinor"] == baseline_cash + 1900, "Payment retries reduced cash more than once.")
        mismatch_key = str(uuid.uuid4()); mismatch = concurrent(path, (200, 300), mismatch_key)
        require(sorted(r[0] for r in mismatch) == [200, 409], "Concurrent mismatched key reuse did not produce one winner and one conflict.")
        winner = next(r for r in mismatch if r[0] == 200)
        require(self.database.facts(session["user"], mismatch_key, winner[1]["id"]) == {"receipts": 1, "payments": 1, "audits": 1}, "Mismatched key reuse created additional facts.")
        code, error, _ = self.api(session, f"/obligations/{fixture['expense']}/reservation", "PUT", {"amountMinor": 1}, mismatch_key)
        require(code == 409 and error.get("error", {}).get("code") == "IDEMPOTENCY_CONFLICT", "Cross-route key reuse was not rejected.")
        independent = concurrent(path, (500, 500))
        require(sorted(r[0] for r in independent) == [200, 409], "Distinct concurrent payments exceeded the remaining obligation.")
        item = next(o for o in self.ok(session, "/obligations") if o["id"] == fixture["expense"])
        remaining = item["amountMinor"] - item["paidMinor"]
        self.ok(session, path, "POST", {"amountMinor": remaining})
        self.ok(session, f"/obligations/{fixture['debt_obligation']}/pay", "POST", {"amountMinor": 1000, "principalMinor": 1000})
        require(self.ok(session, "/me")["availableMinor"] == baseline_cash, "Synthetic income/payments did not return cash to its baseline.")
        fixture_payments = [p for p in self.ok(session, "/payments") if p["obligationId"] in (fixture["expense"], fixture["debt_obligation"])]
        require(sum(p["amountMinor"] for p in fixture_payments) == 2000, "Payment persistence did not match synthetic cash changes.")
        require(all(p["userId"] == session["user"] for p in fixture_payments), "Payment ownership changed.")

    def preserve_existing(self, sessions, snapshots):
        for session, original in zip(sessions, snapshots):
            current = self.snapshot(session)
            require(current["/me"] == original["/me"], "The completed run changed pre-existing wallet values.")
            for path in LISTS:
                records = {r["id"]: r for r in current[path]}
                require(all(records.get(r["id"]) == r for r in original[path]), "The completed run changed a pre-existing financial record.")
        self.passed("existing_wallets_and_financial_records_preserved")

    def sql_checks(self, sessions, fixtures):
        role = self.database.execute("BEGIN READ ONLY;\n" + (ROOT / "database/verify-runtime.sql").read_text() + "\nROLLBACK;")
        require(role.returncode == 0, "The actual runtime role/FORCE RLS/policy/grant audit failed.")
        commands = ["BEGIN READ ONLY;"]
        for index in (0, 1, None, 0, 1, None):
            own = sessions[index]["user"] if index is not None else str(uuid.UUID(int=0))
            foreign = sessions[1-index]["user"] if index is not None else None
            commands.append(f"SELECT set_config('budgee.user_id','{own}',true);")
            counts = " + ".join(f"(SELECT count(*) FROM budgee.{table}" + (f" WHERE \"UserId\"='{foreign}'" if foreign else "") + ")" for table in TABLES)
            commands.append(f"SELECT json_build_object('foreign_rows', {counts}, 'pid', pg_backend_pid());")
        commands.append("ROLLBACK;")
        result = self.database.execute("\n".join(commands))
        require(result.returncode == 0, "Direct pooled-session RLS reads failed.")
        rows = [json.loads(line) for line in result.stdout.splitlines() if line.startswith("{")]
        require(len(rows) == 6 and all(row["foreign_rows"] == 0 for row in rows) and len({row["pid"] for row in rows}) == 1, "Direct same-session tenant/anonymous isolation failed.")
        for table, column in (("payments", "AmountMinor"), ("audit_events", "Action"), ("mutation_receipts", "ResultJson")):
            for sql in (f'UPDATE budgee.{table} SET "{column}"="{column}" WHERE false', f"DELETE FROM budgee.{table} WHERE false"):
                result = self.database.execute("\\set VERBOSITY sqlstate\nBEGIN; " + sql + "; ROLLBACK;")
                require(result.returncode != 0 and "42501" in result.stderr, "An immutable financial table allowed restricted-role UPDATE/DELETE privileges.")
        user = sessions[0]["user"]; foreign = sessions[1]["user"]
        id_new, receipt, audit, payment = [str(uuid.uuid4()) for _ in range(4)]
        denied = self.database.execute(f"\\set VERBOSITY sqlstate\nBEGIN; SELECT set_config('budgee.user_id','{user}',true); INSERT INTO budgee.audit_events (\"Id\",\"UserId\",\"Action\",\"EntityId\",\"CreatedAt\") VALUES ('{id_new}','{foreign}','BG11Rls','{id_new}',now()); ROLLBACK;")
        require(denied.returncode != 0 and "42501" in denied.stderr, "A raw cross-tenant INSERT was not denied by RLS.")
        wrong_parent = self.database.execute(f"\\set VERBOSITY sqlstate\nBEGIN; SELECT set_config('budgee.user_id','{user}',true); INSERT INTO budgee.payments (\"Id\",\"UserId\",\"ObligationId\",\"AmountMinor\",\"ConfirmedAt\") VALUES ('{id_new}','{user}','{fixtures[1]['expense']}',1,now()); ROLLBACK;")
        require(wrong_parent.returncode != 0 and "23503" in wrong_parent.stderr, "A composite tenant foreign key accepted another tenant's obligation.")
        cash_before = self.ok(sessions[0], "/me")["availableMinor"]
        rollback = self.database.execute(f"""\\set VERBOSITY sqlstate
            BEGIN; SELECT set_config('budgee.user_id','{user}',true);
            SELECT pg_advisory_xact_lock(hashtextextended('{user}',0));
            UPDATE budgee.wallets SET "AvailableMinor"="AvailableMinor"+1 WHERE "UserId"='{user}';
            INSERT INTO budgee.audit_events ("Id","UserId","Action","EntityId","CreatedAt") VALUES ('{audit}','{user}','BG11Rollback','{payment}',now());
            INSERT INTO budgee.mutation_receipts ("Id","UserId","Key","Fingerprint","ResultJson") VALUES ('{receipt}','{user}','{receipt}','{'b'*64}','{{}}');
            INSERT INTO budgee.payments ("Id","UserId","ObligationId","AmountMinor","ConfirmedAt") VALUES ('{payment}','{user}','{fixtures[0]['expense']}',-1,now());
            ROLLBACK;""")
        require(rollback.returncode != 0 and "23514" in rollback.stderr, "The synthetic transaction did not exercise a database CHECK rollback.")
        require(self.ok(sessions[0], "/me")["availableMinor"] == cash_before, "Failed provider transaction retained a cash update.")
        facts = self.database.read(user, f"json_build_object('receipt',(SELECT count(*) FROM budgee.mutation_receipts WHERE \"Key\"='{receipt}'),'audit',(SELECT count(*) FROM budgee.audit_events WHERE \"Id\"='{audit}'),'payment',(SELECT count(*) FROM budgee.payments WHERE \"Id\"='{payment}'))")
        require(all(count == 0 for count in facts.values()), "Failed provider transaction retained immutable facts.")
        self.passed("restricted_role_sql_same_session_rls_and_immutable_grants", {"tables_checked": 7, "tenant_switches_on_one_backend": 6})
        self.passed("provider_transaction_rollback", {"cash_audit_receipt_payment_preserved": True, "boundary": "direct restricted-role SQL transaction; API rollback separately covered by automated tests"})

    def rate_limit(self, sessions):
        with ThreadPoolExecutor(max_workers=12) as pool:
            responses = list(pool.map(lambda _: self.api(sessions[0], "/me"), range(150)))
        require(all(r[0] in (200, 429) for r in responses) and any(r[0] == 429 for r in responses), "A burst did not exercise the per-user quota reliably.")
        key = str(uuid.uuid4())
        code, body, headers = self.api(sessions[0], "/expenses", "POST", {"name": self.marker + "-rejected", "amountMinor": 1, "firstOn": datetime.now(timezone(timedelta(hours=8))).date().isoformat(), "frequency": "Once", "essential": True}, key)
        require(code == 429 and body.get("error", {}).get("code") == "RATE_LIMITED", "An exhausted user's write did not return the stable quota error.")
        require(body["error"]["requestId"] == headers.get("X-Request-Id"), "Quota error request ID mismatch.")
        delay = int(headers.get("Retry-After", "0"))
        require(1 <= delay <= 60, "Quota response lacks a valid retry delay.")
        require(self.database.facts(sessions[0]["user"], key)["receipts"] == 0, "A rate-limited write created a receipt.")
        require(self.api(sessions[1], "/me")[0] == 200 and request(self.origin + "/health/live")[0] == 200, "Another user's quota or public health was affected.")
        self.passed("live_rate_limit_and_rejected_write_preservation", {"retry_after_seconds": delay})
        print("Waiting for the tested quota window to reset before rotation checks.", flush=True)
        time.sleep(delay + 1)

    def rotation_and_expiry(self, original, publishable):
        require(self.api(original, "/me")[0] == 200, "Original provider token is not currently accepted.")
        print("\nCredential change requires the operator: open the Staging-Budgee JWT Signing Keys settings page.")
        print(f"https://supabase.com/dashboard/project/{PROJECT}/settings/jwt")
        print("Create or select an asymmetric ES256/RS256 standby key. Keep the current key trusted; do not revoke/delete it.")
        target = input("Standby key ID (public ID only): ").strip()
        require(target and target != original["kid"] and len(target) <= 128, "Use the public ID of a different standby key.")
        deadline = time.monotonic() + 25 * 60
        while True:
            code, document, _ = request(AUTH + "/auth/v1/.well-known/jwks.json")
            require(code == 200 and isinstance(document, dict), "Public JWKS discovery failed.")
            if any(key.get("kid") == target and key.get("kty") in ("EC", "RSA") for key in document.get("keys", [])):
                break
            require(time.monotonic() < deadline, "Standby key did not become discoverable; rotation was not performed by this runner.")
            print("Waiting for the standby public key to appear through provider caches...", flush=True)
            time.sleep(30)
        require(original["expires"] > time.time() + 120, "Too little lifetime remains to test old/new key overlap; start a fresh run without revoking keys.")
        print("Standby public key is discoverable. In the dashboard, rotate to that standby key; keep the previous key trusted.")
        input("Press Enter after you have performed the rotation: ")
        rotated = refresh(original, publishable)
        self.secrets.extend((rotated["token"], rotated.get("refresh") or ""))
        require(rotated["kid"] == target and rotated["kid"] != original["kid"], "Refreshed provider token was not signed by the selected new key.")
        deadline = time.monotonic() + 10 * 60
        started = time.monotonic()
        while True:
            code = self.api(rotated, "/me")[0]
            if code == 200:
                break
            require(code == 401 and time.monotonic() < deadline, "New real-provider signing key was not accepted after cache refresh.")
            print("Waiting for the API's JWKS cache to refresh the new signing key...", flush=True)
            time.sleep(10)
        require(time.time() < original["expires"] and self.api(original, "/me")[0] == 200, "The old, still-valid token was not accepted during key overlap.")
        self.passed("real_provider_signing_key_rotation_overlap", {"key_changed": True, "new_key_acceptance_seconds": round(time.monotonic()-started, 2)})
        print("Waiting for the ORIGINAL, unmodified token to expire. Leave this terminal and API running.", flush=True)
        while time.time() <= original["expires"] + 35:
            remaining = max(0, int(original["expires"] + 36 - time.time()))
            print(f"Genuine expiry check: approximately {max(1, (remaining+59)//60)} minute(s) remaining.", flush=True)
            time.sleep(min(60, remaining or 1))
        code, document, _ = request(AUTH + "/auth/v1/.well-known/jwks.json")
        require(code == 200 and any(key.get("kid") == original["kid"] for key in document.get("keys", [])),
                "The original key is no longer advertised as trusted; an expiry-only rejection cannot be attributed safely.")
        require(self.api(original, "/me")[0] == 401, "The original real-provider token remained accepted after expiry plus clock tolerance.")
        fresh = refresh(rotated, publishable)
        self.secrets.extend((fresh["token"], fresh.get("refresh") or ""))
        require(self.api(fresh, "/me")[0] == 200, "A fresh session was not accepted after the expiry check.")
        self.passed("genuine_provider_token_expiry_and_fresh_session", {"unmodified_expired_token_status": 401, "fresh_token_status": 200})


def transport_checks(database):
    result = database.execute("SELECT json_build_object('role',current_user,'tls',(SELECT ssl FROM pg_stat_ssl WHERE pid=pg_backend_pid()));")
    require(result.returncode == 0, "Restricted-role verified-TLS authentication failed.")
    evidence = json.loads(result.stdout.strip().splitlines()[-1])
    require(evidence == {"role": "budgee_api", "tls": True}, "The actual database role or TLS state is incorrect.")
    wrong = database.execute("SELECT 1;", password="bg11-invalid-" + str(uuid.uuid4()))
    require(wrong.returncode != 0 and "password authentication failed" in wrong.stderr.lower(), "Incorrect runtime-password rejection failed.")
    address = socket.getaddrinfo(HOST, 5432, socket.AF_INET, socket.SOCK_STREAM)[0][4][0]
    hostname = database.connection.replace(f"host={HOST}", f"host=bg11-invalid-host.example hostaddr={address}")
    wrong_host = database.execute("SELECT 1;", connection=hostname)
    require(wrong_host.returncode != 0 and "does not match host name" in wrong_host.stderr.lower(), "Certificate hostname mismatch was not verified.")
    with tempfile.TemporaryDirectory(prefix="bg11-ca-") as folder:
        ca, key = Path(folder)/"ca.crt", Path(folder)/"key.pem"
        generated = subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1", "-subj", "/CN=BG11-Untrusted-CA", "-keyout", str(key), "-out", str(ca)], capture_output=True, timeout=30)
        require(generated.returncode == 0, "Temporary untrusted-CA fixture generation failed.")
        wrong_ca = database.execute("SELECT 1;", connection=database.connection.replace(str(CERT), str(ca)))
        require(wrong_ca.returncode != 0 and "certificate verify failed" in wrong_ca.stderr.lower(), "Untrusted certificate authority rejection was not verified.")


def start_api(database, port, logs):
    with socket.socket() as probe:
        try:
            probe.bind(("127.0.0.1", port))
        except OSError:
            raise CheckFailed("The validation port is busy; use --port with another local port. No existing server was stopped.") from None
    env = {k: v for k, v in os.environ.items() if not k.startswith("PG")}
    env.update({"PGPASSWORD": database.password, "ASPNETCORE_ENVIRONMENT": "Development", "ASPNETCORE_URLS": f"http://127.0.0.1:{port}",
                "Supabase__Url": AUTH, "AllowedHosts": "127.0.0.1;localhost", "ConnectionStrings__Budgee": f'Host={HOST};Port=5432;Database=postgres;Username={USER};SSL Mode=VerifyFull;Root Certificate="{CERT}";Maximum Pool Size=5;Application Name=BG11Validation',
                "Logging__LogLevel__Default": "Warning", "Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command": "Trace", "Logging__LogLevel__Npgsql.Command": "Trace", "Logging__LogLevel__Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerHandler": "Trace"})
    # Login MFA needs SMTP settings. Without them, run this Development API with MFA off (allowed only in Development).
    if not env.get("Smtp__Host"):
        env["Security__MfaRequired"] = "false"
    try:
        process = subprocess.Popen(["dotnet", str(ROOT/"backend/Budgee.Api/bin/Release/net10.0/Budgee.Api.dll")], cwd=ROOT, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    finally:
        env.clear()
    thread = threading.Thread(target=logs.consume, args=(process.stdout,), daemon=True); thread.start()
    deadline = time.monotonic()+60
    while process.poll() is None and time.monotonic() < deadline:
        try:
            if request(f"http://127.0.0.1:{port}/health/ready")[0] == 200:
                return process, thread
        except CheckFailed:
            pass
        time.sleep(1)
    process.terminate(); process.wait(timeout=10); thread.join(timeout=5)
    raise CheckFailed("The validation API did not become ready; private startup diagnostics were suppressed.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=5082)
    parser.add_argument("--financial-only", action="store_true", help="Run financial/SQL/TLS/log checks only; report remains INCOMPLETE without rotation/expiry.")
    args = parser.parse_args()
    require(sys.stdin.isatty(), "Run this in your own terminal; credentials are accepted only at hidden prompts.")
    require(1 <= args.port <= 65535, "Choose a valid local port.")
    require(all(shutil.which(command) for command in ("dotnet", "psql", "openssl", "git", "curl")), "Install the documented local .NET, psql, openssl, Git and curl prerequisites.")
    config = json.loads((ROOT/"mobile/budgee_app/config/local.json").read_text())
    require(config.get("SUPABASE_URL") == AUTH and config.get("SUPABASE_PUBLISHABLE_KEY", "").startswith("sb_publishable_"), "Publishable local settings must match Staging-Budgee.")
    provider_preflight()
    print("PASS: Supabase verified HTTPS and signing-key discovery (before password prompts)", flush=True)
    source = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    dirty = subprocess.check_output(["git", "diff", "HEAD", "--name-only", "--", "backend"], cwd=ROOT, text=True).splitlines()
    require(not any('/obj/' not in p and '/bin/' not in p for p in dirty), "Review uncommitted backend source changes before live validation.")
    subprocess.run(["dotnet", "restore", "Budgee.slnx", "--locked-mode"], cwd=ROOT, check=True)
    subprocess.run(["dotnet", "build", "backend/Budgee.Api", "--configuration", "Release", "--no-restore"], cwd=ROOT, check=True)
    print("Target: Staging-Budgee. Use two disposable, confirmed app users; existing test wallets are supported.")
    print("Only new synthetic facts are added. A successful financial phase returns cash to its baseline and preserves all prior records.")
    print("Passwords, tokens, financial snapshots and raw logs stay in process memory. No migration, user deletion or automatic signing-key change is performed.")
    database = Database(getpass.getpass("budgee_api runtime password (hidden): "))
    require(bool(database.password), "No runtime password supplied.")
    validation = Validation(f"http://127.0.0.1:{args.port}", database, ROOT/"artifacts/bg11-live-validation.json", source)
    validation.secrets.append(database.password)
    process = thread = None
    logs = Logs()
    try:
        validation.passed("provider_verified_https_and_signing_key_discovery")
        transport_checks(database)
        validation.passed("verified_tls_wrong_password_hostname_and_ca_rejection")
        process, thread = start_api(database, args.port, logs)
        validation.passed("final_code_runtime_readiness", {"api_origin": validation.origin, "api_dll_sha256": hashlib.sha256((ROOT/"backend/Budgee.Api/bin/Release/net10.0/Budgee.Api.dll").read_bytes()).hexdigest()})
        sessions = []
        for alias in ("A", "B"):
            email = input(f"Disposable app user {alias} email: ").strip()
            password = getpass.getpass(f"App user {alias} password (hidden): ")
            session = sign_in(email, password, config["SUPABASE_PUBLISHABLE_KEY"])
            password = email = None
            sessions.append(session); validation.secrets.extend((session["token"], session.get("refresh") or ""))
        require(sessions[0]["user"] != sessions[1]["user"], "Select two different registered users.")
        snapshots = [validation.setup_wallet(session) for session in sessions]
        require(all(snapshot["/me"]["availableMinor"] <= 1_000_000_000_000 - 2000 for snapshot in snapshots), "A test wallet is too near the monetary limit to add temporary synthetic funds safely.")
        validation.authentication(sessions)
        fixtures = [validation.create_fixture(session, alias) for session, alias in zip(sessions, ("A", "B"))]
        validation.report["synthetic_fixtures"] = fixtures; validation.save()
        validation.isolation(sessions, fixtures)
        for session, fixture, snapshot in zip(sessions, fixtures, snapshots):
            validation.payment_checks(session, fixture, snapshot["/me"]["availableMinor"])
        validation.passed("concurrent_payment_receipt_audit_counts_and_mismatched_keys", {"tenants_checked": 2, "cash_delta_after_synthetic_transactions": 0})
        validation.preserve_existing(sessions, snapshots)
        validation.sql_checks(sessions, fixtures)
        # Malformed input exercises development's exception response/log boundary without changing records.
        payload = ('{"availableMinor":' + validation.marker + '}').encode()
        headers = {"Authorization": "Bearer " + sessions[0]["token"], "Content-Type": "application/json", "Idempotency-Key": str(uuid.uuid4())}
        try:
            response = HTTP.open(urllib.request.Request(validation.origin + "/api/v1/me", data=payload, headers=headers), timeout=30)
        except urllib.error.HTTPError as error:
            response = error
        with response:
            content = response.read().decode()
            require(response.code in (400, 500), "Malformed input unexpectedly succeeded.")
            require(validation.marker not in content and all(secret not in content for secret in validation.secrets if secret), "A rejected response exposed private input or credentials.")
        validation.rate_limit(sessions)
        database.password = ""
        if not args.financial_only:
            validation.rotation_and_expiry(sessions[0], config["SUPABASE_PUBLISHABLE_KEY"])
        process.terminate(); process.wait(timeout=10); thread.join(timeout=5)
        captured = logs.text()
        require(all(secret not in captured for secret in validation.secrets if secret) and validation.marker not in captured and "INSERT INTO" not in captured,
                "Sensitive data appeared in captured API logs; raw logs were not saved.")
        validation.passed("live_response_and_log_redaction", {"verbose_diagnostics_requested": True, "captured_log_lines": len(logs.lines), "raw_logs_saved": False})
        validation.report["result"] = "INCOMPLETE" if args.financial_only else "PASS"
        validation.report["finished_at"] = datetime.now(timezone.utc).isoformat(); validation.save()
        print("\n" + validation.report["result"] + ": BG-11 live validation.")
        if args.financial_only:
            print("Real signing-key rotation and genuine token expiry remain pending; this result does not close BG-11.")
        print("Evidence:", validation.path)
    except BaseException as error:
        validation.report["result"] = "INCOMPLETE" if isinstance(error, KeyboardInterrupt) else "FAIL"
        validation.report["stopped_at"] = datetime.now(timezone.utc).isoformat()
        validation.report["reason"] = str(error) if isinstance(error, CheckFailed) else "Interrupted or unexpected failure; private details suppressed."
        validation.save()
        raise
    finally:
        if process is not None and process.poll() is None:
            process.terminate()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill(); process.wait()
        if thread is not None:
            thread.join(timeout=5)
        database.password = ""; validation.secrets.clear()


if __name__ == "__main__":
    try:
        main()
    except CheckFailed as error:
        raise SystemExit("Check stopped: " + str(error)) from None
    except KeyboardInterrupt:
        raise SystemExit("Validation interrupted. Partial evidence and synthetic fixtures were retained; credentials were not saved.") from None
    except Exception:
        raise SystemExit("Check stopped: unexpected setup, transport or response failure. Private details were not printed.") from None
