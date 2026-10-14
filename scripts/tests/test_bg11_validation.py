import base64
import importlib.util
import json
from pathlib import Path
import subprocess
import tempfile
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
