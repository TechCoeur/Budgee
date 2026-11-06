import base64
import importlib.util
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import ssl
import subprocess
import tempfile
import threading
import time
import unittest
from unittest.mock import patch
import uuid

SPEC = importlib.util.spec_from_file_location("bg11", Path(__file__).resolve().parents[1]/"validate-bg11.py")
bg11 = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(bg11)


def session_payload(**changes):
    claims = {"sub": str(uuid.uuid4()), "session_id": str(uuid.uuid4()), "role": "authenticated", "aud": "authenticated",
              "iss": bg11.AUTH + "/auth/v1", "is_anonymous": False, "exp": int(time.time()) + 3600}
    claims.update(changes)
    encode = lambda value: base64.urlsafe_b64encode(json.dumps(value).encode()).decode().rstrip("=")
    return {"access_token": encode({"alg": "ES256", "kid": "public-key"}) + "." + encode(claims) + ".signature", "refresh_token": "PRIVATE_REFRESH"}


class LiveValidationTests(unittest.TestCase):
    def validation(self, folder, database=None):
        return bg11.Validation("http://127.0.0.1:5082", database, Path(folder)/"evidence.json", "source-revision")

    def test_provider_https_uses_verified_system_transport_with_private_stdin(self):
        private = {'password': 'PRIVATE "quote" \\ path\nnewline\t🙂 $()`', 'refresh_token': 'PRIVATE_REFRESH'}
        received = []

        class Handler(BaseHTTPRequestHandler):
            def do_POST(self):
                received.append((self.path, self.headers['Authorization'], json.loads(self.rfile.read(int(self.headers['Content-Length'])))))
                response = b'{"ok":true}'
                self.send_response(200)
                self.send_header('Content-Type', 'application/json')
                # A complete HTTP frame avoids relying on a TLS socket EOF;
                # stricter curl/OpenSSL builds reject an unclean TLS close.
                self.send_header('Content-Length', str(len(response)))
                self.end_headers()
                self.wfile.write(response)

            def log_message(self, *args):
                pass

        with tempfile.TemporaryDirectory() as folder:
            cert, key = Path(folder)/'cert.pem', Path(folder)/'key.pem'
            subprocess.run(['openssl', 'req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '1', '-subj', '/CN=localhost',
                            '-addext', 'subjectAltName=DNS:localhost', '-keyout', str(key), '-out', str(cert)], check=True, capture_output=True)
            context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER); context.load_cert_chain(cert, key)
            server = ThreadingHTTPServer(('127.0.0.1', 0), Handler)
            server.socket = context.wrap_socket(server.socket, server_side=True)
            worker = threading.Thread(target=server.serve_forever, daemon=True); worker.start()
            origin = f'https://localhost:{server.server_port}'
            real_run = subprocess.run

            def local_fixture_run(args, **kwargs):
                if args[0] == 'curl':
                    # This fixture listens on IPv4. Avoid runner-specific IPv6
                    # localhost resolution while preserving hostname/TLS checks.
                    args = [*args, '--resolve', f'localhost:{server.server_port}:127.0.0.1']
                result = real_run(args, **kwargs)
                if args[0] == 'curl' and result.returncode not in (0, 51, 58, 60, 77, 83, 90, 91):
                    self.fail(f'Local HTTPS fixture transport failed with curl exit {result.returncode}')
                return result

            try:
                with patch.dict(os.environ, {'CURL_CA_BUNDLE': str(cert), 'SSL_CERT_FILE': str(Path(folder)/'missing-python-ca.pem')}), patch.object(bg11, 'AUTH', origin), \
                     patch.object(bg11.HTTP, 'open', side_effect=AssertionError('Python TLS must not be used')), \
                     patch.object(bg11.subprocess, 'run', side_effect=local_fixture_run) as run:
                    self.assertEqual(bg11.request(origin + '/token', {'Authorization': 'Bearer PRIVATE_TOKEN'}, private, 'POST'), (200, {'ok': True}, {}))
                    self.assertEqual(received, [('/token', 'Bearer PRIVATE_TOKEN', private)])
                    args = run.call_args.args[0]
                    self.assertFalse(any('PRIVATE' in arg for arg in args))
                    self.assertEqual(args[1], '--disable')
                    self.assertNotIn('--insecure', args); self.assertNotIn('-k', args); self.assertNotIn('--location', args)
                    # The same trusted certificate must fail for a different hostname.
                    with patch.object(bg11, 'AUTH', origin.replace('localhost', '127.0.0.1')):
                        with self.assertRaisesRegex(bg11.CheckFailed, 'certificate verification failed'):
                            bg11.request(bg11.AUTH + '/token')
                # Without the temporary trust anchor, the self-signed server is rejected.
                with patch.object(bg11, 'AUTH', origin), patch.dict(os.environ, {'CURL_CA_BUNDLE': str(key)}):
                    with self.assertRaisesRegex(bg11.CheckFailed, 'certificate verification failed'):
                        bg11.request(origin + '/token')
            finally:
                server.shutdown(); server.server_close(); worker.join(timeout=5)

    def test_provider_failures_suppress_private_transport_output(self):
        for code, output in ((7, 'PRIVATE_NETWORK_DIAGNOSTIC'), (60, 'PRIVATE_CERT_DIAGNOSTIC')):
            with self.subTest(code=code), patch.object(bg11.subprocess, 'run', return_value=subprocess.CompletedProcess([], code, output, output)):
                with self.assertRaises(bg11.CheckFailed) as error:
                    bg11.request(bg11.AUTH + '/token', body={'password': 'PRIVATE_PASSWORD'}, method='POST')
                self.assertNotIn('PRIVATE', str(error.exception))
        with patch.object(bg11.subprocess, 'run') as run:
            with self.assertRaises(bg11.CheckFailed):
                bg11.request('https://unexpected.example/token', body={'password': 'PRIVATE_PASSWORD'})
            run.assert_not_called()

    def test_provider_preflight_requires_reachable_key_discovery(self):
        for response in ((503, {}, {}), (200, {'keys': []}, {}), (200, None, {})):
            with self.subTest(response=response), patch.object(bg11, 'request', return_value=response):
                with self.assertRaises(bg11.CheckFailed):
                    bg11.provider_preflight()
        with patch.object(bg11, 'request', return_value=(200, {'keys': [{'kid': 'public-id'}]}, {})):
            bg11.provider_preflight()

    def test_signed_provider_claim_shape_is_strict(self):
        valid = session_payload()
        self.assertEqual(bg11.validate_session(valid)["algorithm"], "ES256")
        for change in ({"is_anonymous": True}, {"is_anonymous": "false"}, {"session_id": "bad"},
                       {"sub": str(uuid.UUID(int=0))}, {"exp": int(time.time()) - 100}, {"role": "service_role"},
                       {"iss": "https://other.supabase.co/auth/v1"}, {"aud": "anon"}):
            with self.subTest(change=change), self.assertRaises(bg11.CheckFailed):
                bg11.validate_session(session_payload(**change))

    def test_refresh_cannot_change_owner(self):
        with self.assertRaises(bg11.CheckFailed):
            bg11.validate_session(session_payload(), str(uuid.uuid4()))

    def test_existing_wallet_is_accepted_without_overwriting_it(self):
        with tempfile.TemporaryDirectory() as folder:
            validation = self.validation(folder)
            owner = str(uuid.uuid4())
            wallet = {"id": str(uuid.uuid4()), "userId": owner, "currency": "PHP", "timezone": "Asia/Manila", "availableMinor": 12345}
            validation.api = lambda *args, **kwargs: (200, wallet, {})
            with patch.object(validation, "ok") as writes, patch.object(validation, "snapshot", return_value={"/me": wallet}) as snapshot:
                self.assertEqual(validation.setup_wallet({"user": owner}), {"/me": wallet})
                writes.assert_not_called(); snapshot.assert_called_once()

    def test_wallet_http_errors_are_not_misreported_as_existing_data(self):
        with tempfile.TemporaryDirectory() as folder:
            validation = self.validation(folder)
            for code in (401, 429, 500):
                validation.api = lambda *args, **kwargs: (code, None, {})
                with self.subTest(code=code), self.assertRaisesRegex(bg11.CheckFailed, f"HTTP {code}"):
                    validation.setup_wallet({"user": str(uuid.uuid4())})

    def test_missing_wallet_with_existing_records_is_refused_before_a_write(self):
        with tempfile.TemporaryDirectory() as folder:
            validation = self.validation(folder)
            validation.api = lambda *args, **kwargs: (404, None, {})
            with patch.object(validation, "ok", return_value=[{"id": "private-record"}]) as api:
                with self.assertRaises(bg11.CheckFailed):
                    validation.setup_wallet({"user": str(uuid.uuid4())})
                self.assertEqual(api.call_count, 1)
                self.assertEqual(api.call_args.args[1], "/income-events")

    def test_preexisting_records_must_survive_after_cash_returns(self):
        with tempfile.TemporaryDirectory() as folder:
            validation = self.validation(folder)
            snapshots = [{"/me": {"availableMinor": 123}, **{path: [{"id": path, "value": "private"}] for path in bg11.LISTS}}]
            current = {"/me": {"availableMinor": 123}, **{path: [{"id": path, "value": "changed"}] for path in bg11.LISTS}}
            with patch.object(validation, "snapshot", return_value=current):
                with self.assertRaises(bg11.CheckFailed):
                    validation.preserve_existing([{}], snapshots)
            self.assertEqual(validation.report["result"], "INCOMPLETE")

    def test_new_synthetic_records_are_allowed_while_prior_records_stay_identical(self):
        with tempfile.TemporaryDirectory() as folder:
            validation = self.validation(folder)
            original = {"/me": {"availableMinor": 123}, **{path: [{"id": path, "value": "private"}] for path in bg11.LISTS}}
            current = {"/me": {"availableMinor": 123}, **{path: [{"id": "new", "value": "synthetic"}, *original[path]] for path in bg11.LISTS}}
            with patch.object(validation, "snapshot", return_value=current):
                validation.preserve_existing([{}], [original])
            self.assertEqual(validation.report["checks"]["existing_wallets_and_financial_records_preserved"]["result"], "PASS")

    def test_partial_report_has_no_credentials_or_financial_snapshots(self):
        with tempfile.TemporaryDirectory() as folder:
            validation = self.validation(folder)
            validation.secrets.extend(("PRIVATE_PASSWORD", "PRIVATE_TOKEN"))
            validation.passed("sample", {"count": 1})
            stored = validation.path.read_text()
            self.assertNotIn("PRIVATE_PASSWORD", stored); self.assertNotIn("PRIVATE_TOKEN", stored)
            self.assertNotIn("availableMinor", stored)
            self.assertEqual(json.loads(stored)["result"], "INCOMPLETE")

    def test_psql_password_is_process_only_and_transaction_probe_is_read_only(self):
        database = bg11.Database("PRIVATE_PASSWORD")
        completed = subprocess.CompletedProcess([], 0, 'tenant\n{"count":1}\n', "")
        with patch.object(bg11.subprocess, "run", return_value=completed) as run:
            self.assertEqual(database.read(str(uuid.uuid4()), "json_build_object('count',1)"), {"count": 1})
            self.assertNotIn("PRIVATE_PASSWORD", " ".join(run.call_args.args[0]))
            self.assertIn("BEGIN READ ONLY", run.call_args.kwargs["input"])
            self.assertIn("ROLLBACK", run.call_args.kwargs["input"])
        with self.assertRaises(ValueError):
            database.read("not-a-uuid';DROP TABLE", "1")

    def test_database_probe_failure_suppresses_private_provider_error(self):
        database = bg11.Database("PRIVATE_PASSWORD")
        completed = subprocess.CompletedProcess([], 1, "", "PRIVATE_PROVIDER_ERROR")
        with patch.object(bg11.subprocess, "run", return_value=completed):
            with self.assertRaises(bg11.CheckFailed) as error:
                database.read(str(uuid.uuid4()), "1")
            self.assertNotIn("PRIVATE_PROVIDER_ERROR", str(error.exception))

    def test_expiry_is_not_claimed_from_an_edited_token(self):
        with tempfile.TemporaryDirectory() as folder:
            validation = self.validation(folder)
            original = bg11.validate_session(session_payload())
            validation.api = lambda *args, **kwargs: (200, None, {})
            with patch("builtins.input", return_value=original["kid"]):
                with self.assertRaises(bg11.CheckFailed):
                    validation.rotation_and_expiry(original, "publishable")
            self.assertNotIn("genuine_provider_token_expiry_and_fresh_session", validation.report["checks"])


if __name__ == "__main__":
    unittest.main()
