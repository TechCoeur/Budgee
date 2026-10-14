#!/usr/bin/env python3
"""Verify real Supabase sessions against empty disposable Budgee accounts."""
import base64
from datetime import datetime, timedelta, timezone
import getpass
import json
from pathlib import Path
import subprocess
import sys
import urllib.error
import urllib.parse
import urllib.request
import uuid

ROOT = Path(__file__).resolve().parents[1]
AUTH = "https://fnnuwjviishndhkpuhyq.supabase.co"
HTTP = urllib.request.build_opener(urllib.request.ProxyHandler({}))


class CheckFailed(Exception):
    pass


def require(condition, label):
    if not condition:
        raise CheckFailed(label)


def decode(segment):
    return json.loads(base64.urlsafe_b64decode(segment + "=" * (-len(segment) % 4)))


def check_api_ready(origin):
    try:
        with HTTP.open(origin + "/health/ready", timeout=15) as response:
            require(response.code == 200, "Local Budgee server is not ready; restart run-development-api.py and wait for PASS")
    except urllib.error.HTTPError:
        raise CheckFailed("Local Budgee server is not ready; restart run-development-api.py and wait for PASS") from None
    except (urllib.error.URLError, TimeoutError, OSError):
        raise CheckFailed("Cannot reach the local Budgee server. Run run-development-api.py in the first terminal, wait for PASS and leave it running; run this check in a second terminal.") from None


def sign_in(email, password, key, alias):
    # Password goes to curl over stdin, never command-line arguments or a file.
    request = json.dumps({"email": email, "password": password})
    try:
        response = subprocess.run([
            "curl", "--silent", "--show-error", "--max-time", "20",
            "--header", "apikey: " + key, "--header", "Content-Type: application/json",
            "--data-binary", "@-", AUTH + "/auth/v1/token?grant_type=password",
        ], input=request, text=True, capture_output=True, timeout=25)
    except (OSError, subprocess.SubprocessError):
        raise CheckFailed(f"Budgee test account {alias}: cannot contact Supabase; check your internet connection and that curl is installed") from None
    require(response.returncode == 0, f"Budgee test account {alias}: Supabase sign-in connection failed; check your internet connection")
    try:
        session = json.loads(response.stdout)
    except ValueError:
        raise CheckFailed(f"Budgee test account {alias}: Supabase returned an unexpected sign-in response; retry later") from None
    require(isinstance(session, dict), f"Budgee test account {alias}: unexpected Supabase sign-in response")
    if not session.get("access_token"):
        # Only our own messages are displayed; provider text may contain private data.
        guidance = {
            "invalid_credentials": "Email/password was not accepted. Check that this Budgee test user exists in Staging-Budgee Authentication > Users and use its app password.",
            "email_not_confirmed": "Confirm this Budgee test user's email before retrying.",
            "user_banned": "This Budgee test user is banned; use an active disposable user.",
            "over_request_rate_limit": "Too many sign-in attempts; wait a few minutes before retrying.",
            "email_provider_disabled": "Email/password authentication is disabled for this project.",
        }.get(session.get("error_code"), "Check this Budgee test user's registration, app password and email confirmation in Staging-Budgee Authentication > Users.")
        raise CheckFailed(f"Budgee test account {alias}: {guidance} Supabase dashboard and database passwords do not sign in to Budgee.")
    require(bool(session.get("user", {}).get("email_confirmed_at")), "Test account is not email-confirmed")
    token = session["access_token"]
    header, claims = (decode(part) for part in token.split(".")[:2])
    require(header.get("alg") in ("ES256", "RS256"), "Provider session is not asymmetrically signed")
    require(claims.get("iss") == AUTH + "/auth/v1" and claims.get("role") == "authenticated" and
            not claims.get("is_anonymous") and claims.get("aud") == "authenticated", "Unexpected provider identity claims")
    return token, claims["sub"], header["alg"]


def api(origin, token, path, method="GET", body=None):
    headers = {"Authorization": "Bearer " + token}
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        headers.update({"Content-Type": "application/json", "Idempotency-Key": str(uuid.uuid4())})
    request = urllib.request.Request(origin + "/api/v1" + path, data=data, headers=headers, method=method)
    try:
        response = HTTP.open(request, timeout=15)
    except urllib.error.HTTPError as error:
        response = error
    except (urllib.error.URLError, TimeoutError, OSError):
        raise CheckFailed("Connection to the local Budgee server failed during verification; keep the first terminal running") from None
    with response:
        raw = response.read()
        try:
            return response.code, json.loads(raw) if raw else None
        except ValueError:
            raise CheckFailed(f"Local Budgee server returned an unexpected response (HTTP {response.code})") from None


def altered_token(token, kind):
    header, payload, signature = token.split(".")
    if kind == "signature":
        value = bytearray(base64.urlsafe_b64decode(signature + "=" * (-len(signature) % 4)))
        value[0] ^= 1
        signature = base64.urlsafe_b64encode(value).decode().rstrip("=")
    else:
        value = decode(header)
        if kind == "kid":
            value["kid"] = "bg9-untrusted-signing-key"
        else:
            value["alg"] = "HS256"
        header = base64.urlsafe_b64encode(json.dumps(value).encode()).decode().rstrip("=")
    return ".".join((header, payload, signature))


def main():
    require(sys.stdin.isatty(), "Run this check in your own terminal; enter passwords only at the hidden prompts")
    runtime = json.loads((ROOT / "artifacts/bg9-runtime-connection-check.json").read_text())
    origin = runtime["api_origin"].rstrip("/")
    url = urllib.parse.urlparse(origin)
    require(url.scheme == "http" and url.hostname in ("127.0.0.1", "localhost", "::1") and
            not url.username and not url.password and not url.path and not url.query and not url.fragment,
            "API origin must be the local development server")
    check_api_ready(origin)
    config = json.loads((ROOT / "mobile/budgee_app/config/local.json").read_text())
    require(config["SUPABASE_URL"] == AUTH and config["SUPABASE_PUBLISHABLE_KEY"].startswith("sb_publishable_"),
            "Mobile publishable configuration does not match Staging-Budgee")
    accounts_file = ROOT / "artifacts/bg9-test-accounts.json"
    accounts = json.loads(accounts_file.read_text()) if accounts_file.exists() else {}
    print("This check uses two EMPTY disposable, confirmed accounts and creates synthetic wallet/expense fixtures.")
    print("Use Budgee app users registered in Staging-Budgee Authentication > Users, with their app passwords.")
    print("Your Supabase dashboard login and budgee_api database password are separate credentials.")
    print("If either account already has financial records, it stops before any writes. Fixtures are retained for review.")
    sessions = []
    for alias in ("A", "B"):
        email = accounts.get(alias) or input(f"Disposable account {alias} email: ").strip()
        password = getpass.getpass(f"Budgee test account {alias} app password (hidden): ")
        sessions.append(sign_in(email, password, config["SUPABASE_PUBLISHABLE_KEY"], alias))
        password = None
    require(sessions[0][1] != sessions[1][1], "The accounts must have different registered user IDs")
    for token, _, _ in sessions:
        require(api(origin, token, "/me")[0] == 404, "Use empty disposable accounts; existing wallets were preserved")
        for path in ("/income-events", "/debts", "/obligations", "/payments"):
            require(api(origin, token, path) == (200, []), "Use empty disposable accounts; existing financial records were preserved")
    a, b = sessions[0][0], sessions[1][0]
    for token, cash in ((a, 12345), (b, 3210)):
        require(api(origin, token, "/me", "POST", {"availableMinor": cash, "bufferMinor": 0, "plannedSavingsMinor": 0})[0] == 200,
                "Disposable wallet creation failed")
        status, wallet = api(origin, token, "/me")
        require(status == 200 and wallet["availableMinor"] == cash, "Own-wallet persistence mismatch")
    due = (datetime.now(timezone(timedelta(hours=8))).date() + timedelta(days=1)).isoformat()
    require(api(origin, a, "/expenses", "POST", {"name": "BG-9 disposable isolation fixture", "amountMinor": 1000,
                "firstOn": due, "frequency": "Once", "essential": True})[0] == 200, "Disposable expense creation failed")
    status, obligations = api(origin, a, "/obligations")
    require(status == 200 and len(obligations) == 1, "Owner must see exactly its disposable obligation")
    obligation = obligations[0]["id"]
    require(api(origin, b, "/obligations") == (200, []), "Cross-user obligation read was not isolated")
    for suffix, method in (("/pay", "POST"), ("/reservation", "PUT")):
        status, response = api(origin, b, "/obligations/" + obligation + suffix, method, {"amountMinor": 100})
        require(status == 404 and response.get("error", {}).get("code") == "NOT_FOUND", "Cross-user financial write was not denied")
    require(api(origin, a, "/me")[1]["availableMinor"] == 12345 and api(origin, b, "/me")[1]["availableMinor"] == 3210,
            "Denied cross-user operations changed cash")
    preserved = api(origin, a, "/obligations")[1][0]
    require(preserved["paidMinor"] == 0 and preserved["reservedMinor"] == 0, "Denied cross-user operations changed the obligation")
    for kind in ("signature", "kid", "algorithm"):
        require(api(origin, altered_token(a, kind), "/me")[0] == 401, "Modified signature/key/algorithm token was accepted")
    result = {"project_ref": "fnnuwjviishndhkpuhyq", "result": "PASS", "confirmed_registered_accounts": 2,
              "signing_algorithms": [session[2] for session in sessions], "real_jwt_jwks_access": "PASS",
              "own_wallet_persistence": "PASS", "cross_user_reads_and_writes": "PASS", "denied_write_preservation": "PASS",
              "tampered_signature_unknown_kid_and_hs256": "PASS", "dataset": "synthetic fixtures in initially empty disposable accounts; retained"}
    report = ROOT / "artifacts/bg9-real-session-check.json"
    report.write_text(json.dumps(result, indent=2) + "\n")
    print("PASS: confirmed real sessions/JWKS, own-wallet persistence, cross-user denial and unchanged cash/obligations.")
    print("Evidence:", report)


if __name__ == "__main__":
    try:
        main()
    except CheckFailed as error:
        raise SystemExit("Check stopped: " + str(error)) from None
    except (OSError, ValueError, KeyError, IndexError, subprocess.SubprocessError):
        raise SystemExit("Check stopped: transport or response validation failed. Passwords/tokens were not printed.") from None
