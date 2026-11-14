import 'package:budgee_app/core/request_keys.dart';
import 'package:budgee_app/core/secure_session_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';

// Run seed and verify in two separate app processes with the same RUN_ID.
// Uses only synthetic sentinels in a dedicated namespace; no account data.
void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();
  const runId = String.fromEnvironment('STORAGE_RUN_ID');
  const phase = String.fromEnvironment(
    'STORAGE_PHASE',
    defaultValue: 'roundtrip',
  );
  testWidgets('native secure auth storage persists and isolates identities', (
    _,
  ) async {
    expect(runId, isNotEmpty, reason: 'Supply a unique STORAGE_RUN_ID.');
    final namespace = 'bg10-native-$runId';
    final session = SecureSessionStorage(namespace);
    final pkce = SecurePkceStorage(namespace);
    final requests = SecureRequestKeys('$namespace.alice');
    final otherSession = SecureSessionStorage('$namespace.bob');
    final otherPkce = SecurePkceStorage('$namespace.bob');
    const intent = 'synthetic-confirmation-intent';
    try {
      if (phase != 'verify') {
        await session.persistSession('synthetic-session');
        await pkce.setItem(key: 'verifier', value: 'synthetic-pkce');
        final key = await requests.getOrCreate(intent);
        await pkce.setItem(key: 'expected-request-key', value: key);
      }
      expect(await session.hasAccessToken(), true);
      expect(await session.accessToken(), 'synthetic-session');
      expect(await pkce.getItem(key: 'verifier'), 'synthetic-pkce');
      expect(
        await requests.getOrCreate(intent),
        await pkce.getItem(key: 'expected-request-key'),
      );
      expect(await otherSession.accessToken(), isNull);
      expect(await otherPkce.getItem(key: 'verifier'), isNull);
    } finally {
      if (phase != 'seed') {
        await session.removePersistedSession();
        await pkce.removeItem(key: 'verifier');
        await pkce.removeItem(key: 'expected-request-key');
        await requests.remove(intent);
      }
    }
    if (phase != 'seed') {
      expect(await session.hasAccessToken(), false);
      expect(await pkce.getItem(key: 'verifier'), isNull);
    }
  });
}
