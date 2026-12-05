#!/usr/bin/env python3
"""Start Staging-Budgee locally with a hidden, process-only runtime password."""
import argparse
import getpass
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import sys
import time
import urllib.error
import urllib.request
import uuid

ROOT = Path(__file__).resolve().parents[1]
HOST = "aws-0-ap-southeast-2.pooler.supabase.com"
USER = "budgee_api.fnnuwjviishndhkpuhyq"
CERT = ROOT / "database/certificates/supabase-prod-ca-2021.crt"


def http_status(origin, path):
    try:
        with urllib.request.urlopen(origin + path, timeout=3) as response:
            return response.status
    except urllib.error.HTTPError as error:
        return error.code
    except (urllib.error.URLError, TimeoutError):
        return None


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=5080)
    args = parser.parse_args()
    if not sys.stdin.isatty():
        raise SystemExit("Run this helper in your own interactive terminal; never supply a password as an argument or in chat.")
    for command in ("dotnet", "psql"):
        if not shutil.which(command):
            raise SystemExit(f"Required development tool is missing: {command}.")
    if not CERT.is_file():
        raise SystemExit("The dashboard-provided Supabase CA is missing.")
    with socket.socket() as listener:
        try:
            listener.bind(("127.0.0.1", args.port))
        except OSError:
            raise SystemExit("Local port is already in use. Choose --port PORT; no existing service was stopped.") from None
    subprocess.run(["dotnet", "restore", "Budgee.slnx", "--locked-mode"], cwd=ROOT, check=True)
    subprocess.run(["dotnet", "build", "backend/Budgee.Api", "--configuration", "Release", "--no-restore"], cwd=ROOT, check=True)
    print("Target: Staging-Budgee; runtime role budgee_api. Use the NEW runtime password, not the owner password.")
    password = getpass.getpass("budgee_api password (hidden): ")
    if not password:
        raise SystemExit("No password entered; nothing was started.")
    env = {key: value for key, value in os.environ.items() if not key.startswith("PG")}
    env["PGPASSWORD"] = password
    password = None
    # No password is included in the command, connection string, report or file.
    # Both libpq and Npgsql support PGPASSWORD as an injected process secret.
    pg_connection = f"host={HOST} port=5432 dbname=postgres user={USER} sslmode=verify-full sslrootcert='{CERT}' connect_timeout=10"
    query = "SELECT current_user, ssl FROM pg_stat_ssl WHERE pid=pg_backend_pid()"
    probe = subprocess.run(["psql", pg_connection, "--no-psqlrc", "--no-password", "--tuples-only", "--no-align", "--command", query],
                           env=env, capture_output=True, text=True, timeout=20)
    if probe.returncode != 0 or probe.stdout.strip() != "budgee_api|t":
        raise SystemExit("Restricted-role database authentication/TLS check failed. Confirm the runtime password and project; no API was started.")
    invalid_env = dict(env, PGPASSWORD="bg9-invalid-" + str(uuid.uuid4()))
    negative = subprocess.run(["psql", pg_connection, "--no-psqlrc", "--no-password", "--command", "SELECT 1"],
                              env=invalid_env, capture_output=True, text=True, timeout=20)
    if negative.returncode == 0 or "password authentication failed" not in negative.stderr.lower():
        raise SystemExit("Incorrect-password rejection was not verified; no API was started.")
    origin = f"http://127.0.0.1:{args.port}"
    env.update({
        "ASPNETCORE_ENVIRONMENT": "Development",
        "ASPNETCORE_URLS": origin,
        "AllowedHosts": "localhost;127.0.0.1;10.0.2.2",
        "Supabase__Url": "https://fnnuwjviishndhkpuhyq.supabase.co",
        "ConnectionStrings__Budgee": f"Host={HOST};Port=5432;Database=postgres;Username={USER};SSL Mode=VerifyFull;Root Certificate=\"{CERT}\";Maximum Pool Size=5;Timeout=10",
        "Logging__LogLevel__Default": "Warning",
        "Logging__LogLevel__Microsoft.EntityFrameworkCore": "None",
    })
    # Login MFA needs SMTP settings. Without them, run this Development API with MFA off (allowed only in Development).
    if not env.get("Smtp__Host"):
        env["Security__MfaRequired"] = "false"
    artifact_dir = ROOT / "artifacts"
    artifact_dir.mkdir(exist_ok=True)
    dll = ROOT / "backend/Budgee.Api/bin/Release/net10.0/Budgee.Api.dll"
    # Suppress framework startup/error output: unexpected failures may contain connection details.
    process = subprocess.Popen(["dotnet", str(dll)], cwd=ROOT, env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    env.clear()
    try:
        deadline = time.monotonic() + 60
        ready = None
        while time.monotonic() < deadline and process.poll() is None:
            ready = http_status(origin, "/health/ready")
            if ready == 200:
                break
            time.sleep(1)
        result = {
            "project_ref": "fnnuwjviishndhkpuhyq",
            "runtime_role": "budgee_api",
            "authenticated_postgres_tls": "PASS",
            "incorrect_password_rejected": "PASS",
            "api_origin": origin,
            "live_status": http_status(origin, "/health/live"),
            "ready_status": ready,
            "unauthenticated_me_status": http_status(origin, "/api/v1/me"),
            "real_user_sessions": "PENDING; requires disposable confirmed users",
        }
        report = artifact_dir / "bg9-runtime-connection-check.json"
        report.write_text(json.dumps(result, indent=2) + "\n")
        if result["live_status"] != 200 or ready != 200 or result["unauthenticated_me_status"] != 401:
            raise SystemExit("API readiness/authentication-boundary check failed; see the secret-free runtime report.")
        print(f"PASS: restricted role, verified TLS, wrong-password rejection, live/ready=200, unauthenticated API=401.\nEvidence: {report}\nAPI running at {origin}. Keep this terminal open; Ctrl+C stops it.\nThe password was injected only into processes; it was not saved.")
        process.wait()
    except KeyboardInterrupt:
        pass
    finally:
        if process.poll() is None:
            process.terminate()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()


if __name__ == "__main__":
    try:
        main()
    except subprocess.SubprocessError:
        raise SystemExit("A required development command failed or timed out; no password was printed.") from None
