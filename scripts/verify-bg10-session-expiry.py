#!/usr/bin/env python3
"""Verify a revoked, genuinely expired Supabase session against the running local API."""
import getpass
import hashlib
import importlib.util
import json
from pathlib import Path
import subprocess
import sys
import time
import urllib.parse
import uuid

ROOT = Path(__file__).resolve().parents[1]
SPEC = importlib.util.spec_from_file_location("bg10_transport", ROOT / "scripts/validate-bg11.py")
transport = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(transport)
require = transport.require
REPORT = ROOT / "artifacts/bg10-real-session-expiry.json"
PATHS = ("/me", "/income-events", "/debts", "/obligations", "/payments")


def api(origin, session, path, method="GET", body=None):
    headers = {"Authorization": "Bearer " + session["token"]}
    if body is not None:
        headers["Idempotency-Key"] = str(uuid.uuid4())
    return transport.request(origin + "/api/v1" + path, headers, body, method)


def snapshot(origin, session):
    result = {}
    for path in PATHS:
        code, body, _ = api(origin, session, path)
        require(code == 200, "Authenticated financial snapshot failed; no private response was printed.")
        # List order is not a financial fact and may differ between DB reads.
        if isinstance(body, list):
            body = sorted(body, key=lambda row: json.dumps(row, sort_keys=True))
        result[path] = body
    return result


def expired_write_probes(origin, session):
    require(time.time() > session["expires"] + 30,
            "The real token has not expired beyond API clock tolerance; no financial request was sent.")
    statuses = []
    # A random absent ID avoids modifying a real obligation even if validation
    # regresses. Local DB regressions separately cover an existing obligation.
    target = str(uuid.uuid4())
    for method, suffix in (("POST", "pay"), ("PUT", "reservation")):
        code, _, headers = api(origin, session, f"/obligations/{target}/{suffix}", method, {"amountMinor": 1})
        require(code == 401 and headers.get("Cache-Control") == "no-store",
                "An expired financial request did not return 401/no-store.")
        statuses.append(code)
    return statuses


def close_test_session(session, publishable):
    if session is not None:
        transport.request(transport.AUTH + "/auth/v1/logout?scope=local",
                          {"apikey": publishable, "Authorization": "Bearer " + session["token"]}, None, "POST")


def revoke_test_sessions(session, publishable):
    # Supabase authorizes this with this user's own JWT. It affects only this
    # disposable app identity, not dashboard accounts or other app users.
    code, _, _ = transport.request(transport.AUTH + "/auth/v1/logout?scope=global",
                                   {"apikey": publishable, "Authorization": "Bearer " + session["token"]}, None, "POST")
    require(code == 204, "Supabase did not accept this test user's session revocation.")


def main():
    require(sys.stdin.isatty(), "Run this in your own terminal; enter the app password only at its hidden prompt.")
    config = json.loads((ROOT / "mobile/budgee_app/config/local.json").read_text())
    require(config["SUPABASE_URL"] == transport.AUTH, "Use the Staging-Budgee public client configuration.")
    publishable = config["SUPABASE_PUBLISHABLE_KEY"]
    require(publishable.startswith("sb_publishable_"), "Use the project publishable key, never a server secret.")
    origin = config["API_BASE_URL"].rstrip("/")
    url = urllib.parse.urlsplit(origin)
    require(url.scheme == "http" and url.hostname in ("127.0.0.1", "localhost")
            and not url.username and not url.password and not url.path and not url.query and not url.fragment,
            "This helper only targets the local development API.")
    require(transport.request(origin + "/health/ready")[0] == 200, "Keep the development API terminal running and wait for PASS.")
    transport.provider_preflight()
    print("Target: Staging-Budgee and the running local API. Use the disposable account being tested in the app.")
    print("This adds no financial fixtures. Its expired-write probes target a random absent obligation ID.")
    print("Passwords, tokens and financial snapshots remain in process memory; only sanitized results are saved.")
    email = input("Disposable Budgee account email: ").strip()
    password = getpass.getpass("Budgee app password (hidden): ")
    probe = observer = None
    report = {"ticket": "BG-10", "result": "IN_PROGRESS", "api_origin": origin,
              "source_revision": subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()}
    try:
        probe = transport.sign_in(email, password, publishable)
        probe = transport.refresh(probe, publishable)
        require(30 < probe["expires"] - time.time() <= 600,
                "Use the approved temporary five-minute token lifetime before starting this check; no financial write was sent.")
        before = snapshot(origin, probe)
        report.update({"initial_real_sign_in_and_refresh": "PASS", "expires_utc_epoch": probe["expires"],
                       "financial_snapshot_sha256": hashlib.sha256(json.dumps(before, sort_keys=True).encode()).hexdigest()})
        REPORT.parent.mkdir(exist_ok=True)
        REPORT.write_text(json.dumps(report, indent=2) + "\n")
        print("READY: real sign-in, refresh and authenticated reads passed.", flush=True)
        print("Revoking sessions only for the disposable app identity entered above.", flush=True)
        revoke_test_sessions(probe, publishable)
        report["session_revocation_accepted"] = "PASS"
        REPORT.write_text(json.dumps(report, indent=2) + "\n")
        print("PASS: Supabase accepted this disposable user's session revocation. Leave this terminal running.", flush=True)
        while time.time() <= probe["expires"] + 31:
            remaining = probe["expires"] + 32 - time.time()
            print(f"Waiting for genuine token expiry plus clock tolerance: about {max(1, round(remaining))} seconds.", flush=True)
            time.sleep(min(30, max(1, remaining)))
        report["expired_financial_write_statuses"] = expired_write_probes(origin, probe)
        code, body, _ = transport.request(transport.AUTH + "/auth/v1/token?grant_type=refresh_token",
                                         {"apikey": publishable}, {"refresh_token": probe["refresh"]}, "POST")
        require(code in (400, 401, 403) and isinstance(body, dict)
                and body.get("error_code") in ("refresh_token_not_found", "refresh_token_already_used", "session_not_found")
                and "access_token" not in body,
                "Provider refresh was not rejected as a revoked session; check the selected disposable user's session revocation.")
        report["real_revoked_refresh_rejected"] = "PASS"
        observer = transport.sign_in(email, password, publishable)
        require(before == snapshot(origin, observer), "Financial facts changed during the test; inspect the disposable account before proceeding.")
        report.update({"result": "PASS", "fresh_sign_in": "PASS", "financial_facts_unchanged": "PASS",
                       "scope": "real provider API expiry/revocation; app UI behavior is recorded separately; audit/receipt counts covered by isolated DB regression"})
        REPORT.write_text(json.dumps(report, indent=2) + "\n")
        print("PASS: genuine expired financial requests=401, revoked refresh rejected, fresh sign-in succeeds, financial facts unchanged.", flush=True)
        print("Sanitized evidence:", REPORT)
    finally:
        password = email = None
        for session in (probe, observer):
            try:
                close_test_session(session, publishable)
            except transport.CheckFailed:
                pass


if __name__ == "__main__":
    try:
        main()
    except transport.CheckFailed as error:
        raise SystemExit("Check stopped: " + str(error)) from None
    except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError, KeyboardInterrupt):
        raise SystemExit("Check stopped; private credentials/responses were suppressed. Restore temporary lifetimes before leaving the test.") from None
