import importlib.util
from pathlib import Path
import time
import unittest
from unittest.mock import patch

SPEC = importlib.util.spec_from_file_location("bg10_expiry", Path(__file__).resolve().parents[1] / "verify-bg10-session-expiry.py")
expiry = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(expiry)


class ExpiryProbeTests(unittest.TestCase):
    def test_revocation_uses_only_the_authenticated_test_identity(self):
        with patch.object(expiry.transport, "request", return_value=(204, None, {})) as request:
            expiry.revoke_test_sessions({"token": "SYNTHETIC_TEST_SESSION"}, "publishable-test")
            args = request.call_args.args
            self.assertEqual(expiry.transport.AUTH + "/auth/v1/logout?scope=global", args[0])
            self.assertEqual("Bearer SYNTHETIC_TEST_SESSION", args[1]["Authorization"])
            self.assertNotIn("SYNTHETIC_TEST_SESSION", args[0])
        with patch.object(expiry.transport, "request", return_value=(401, None, {})):
            with self.assertRaises(expiry.transport.CheckFailed):
                expiry.revoke_test_sessions({"token": "SYNTHETIC_TEST_SESSION"}, "publishable-test")

    def test_unexpired_token_never_sends_a_financial_request(self):
        with patch.object(expiry, "api") as api:
            with self.assertRaises(expiry.transport.CheckFailed):
                expiry.expired_write_probes("http://localhost:5081", {"expires": time.time() + 300})
            api.assert_not_called()

    def test_rejection_must_be_401_and_no_store_on_both_financial_routes(self):
        with patch.object(expiry, "api", return_value=(401, None, {"Cache-Control": "no-store"})) as api:
            self.assertEqual([401, 401], expiry.expired_write_probes("http://localhost:5081", {"expires": time.time() - 60}))
            self.assertEqual(2, api.call_count)
            self.assertEqual(["POST", "PUT"], [call.args[3] for call in api.call_args_list])
        for response in [(200, {}, {}), (401, None, {})]:
            with patch.object(expiry, "api", return_value=response):
                with self.assertRaises(expiry.transport.CheckFailed):
                    expiry.expired_write_probes("http://localhost:5081", {"expires": time.time() - 60})


if __name__ == "__main__":
    unittest.main()
