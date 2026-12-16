import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'api_client.dart';
import 'authentication.dart';
import 'config.dart';
import 'request_keys.dart';

export 'authentication.dart' show supabaseProvider, authenticationProvider;

final Provider<ApiClient> apiProvider = Provider.autoDispose<ApiClient>((ref) {
  final epoch = ref.watch(authenticationProvider.select((s) => s.epoch));
  final snapshot = ref.read(authenticationProvider);
  final auth = ref.read(authenticationProvider.notifier);
  final client = ApiClient(
    AppConfig.apiUrl,
    () => auth.token(epoch),
    isCurrent: () => auth.isCurrent(epoch),
    onUnauthorized: () => auth.reject(epoch),
    onSessionExpired: (message) => auth.reject(epoch, notice: message),
    onSecondFactorRequired: () => ref.invalidate(securityStatusProvider),
    unlockToken: () => ref.read(unlockTokenProvider),
    onPinRequired: () => ref.read(unlockTokenProvider.notifier).clear(),
    requestKeys: SecureRequestKeys(
      '${Uri.parse(AppConfig.supabaseUrl).host}.${snapshot.session?.user.id}',
    ),
  );
  ref.onDispose(client.close);
  return client;
});

/// Proof that this app run was unlocked (PIN or a fresh email code). Kept in
/// memory only, so every app launch asks for the PIN again. Cleared on sign-out.
final unlockTokenProvider = NotifierProvider<UnlockToken, String?>(
  UnlockToken.new,
);

class UnlockToken extends Notifier<String?> {
  @override
  String? build() {
    ref.watch(authenticationProvider.select((s) => s.epoch));
    return null;
  }

  void set(String token) => state = token;
  void clear() => state = null;
}

/// Whether this sign-in passed its email code, and until when it lasts (15 days).
final FutureProvider<Map<String, dynamic>> securityStatusProvider =
    FutureProvider.autoDispose<Map<String, dynamic>>(
      (ref) async =>
          await ref.watch(apiProvider).get('/security/session')
              as Map<String, dynamic>,
    );
final walletProvider = FutureProvider.autoDispose<Map<String, dynamic>?>((
  ref,
) async {
  try {
    return await ref.watch(apiProvider).get('/me') as Map<String, dynamic>;
  } on ApiFailure catch (e) {
    if (e.status == 404) return null;
    rethrow;
  }
});
final privacyConsentProvider =
    FutureProvider.autoDispose<Map<String, dynamic>?>(
      (ref) async =>
          await ref.watch(apiProvider).get('/privacy/consent')
              as Map<String, dynamic>?,
    );
final deletionStatusProvider = FutureProvider.autoDispose<String>((ref) async {
  final status =
      await ref.watch(apiProvider).get('/me/deletion') as Map<String, dynamic>;
  return status['phase'] as String;
});
final forecastProvider = FutureProvider.autoDispose<Map<String, dynamic>>(
  (ref) async =>
      await ref.watch(apiProvider).get('/plans/current')
          as Map<String, dynamic>,
);
final paydayPlanProvider = FutureProvider.autoDispose<Map<String, dynamic>>(
  (ref) async =>
      await ref.watch(apiProvider).get('/plans/paydays')
          as Map<String, dynamic>,
);
final acceptedPlanProvider = FutureProvider.autoDispose<Map<String, dynamic>?>((
  ref,
) async {
  try {
    return await ref.watch(apiProvider).get('/plans/accepted')
        as Map<String, dynamic>;
  } on ApiFailure catch (e) {
    if (e.status == 404) return null;
    rethrow;
  }
});
final goalsProvider = FutureProvider.autoDispose<List<dynamic>>(
  (ref) async =>
      await ref.watch(apiProvider).get('/savings-goals') as List<dynamic>,
);
final recordsProvider = FutureProvider.autoDispose
    .family<List<dynamic>, String>((ref, path) async {
      final api = ref.watch(apiProvider);
      final pagePath = '$path/page';
      final all = <dynamic>[];
      String? cursor;
      while (true) {
        final query = <String, String>{'limit': '200', 'afterId': ?cursor};
        final uri = Uri(path: pagePath, queryParameters: query);
        final page = await api.get(uri.toString()) as Map<String, dynamic>;
        all.addAll(page['items'] as List<dynamic>);
        final next = page['nextCursor'] as String?;
        if (next == null) return all;
        if (next == cursor || (page['items'] as List<dynamic>).isEmpty) {
          throw const ApiFailure(
            'Could not load the full record list safely. Try again.',
          );
        }
        cursor = next;
      }
    });
final incomeSourcesProvider = FutureProvider.autoDispose<List<dynamic>>(
  (ref) async =>
      await ref.watch(apiProvider).get('/income-sources') as List<dynamic>,
);

void refreshFinancials(WidgetRef ref) {
  ref.invalidate(walletProvider);
  ref.invalidate(forecastProvider);
  ref.invalidate(paydayPlanProvider);
  ref.invalidate(acceptedPlanProvider);
  ref.invalidate(goalsProvider);
  ref.invalidate(recordsProvider);
  ref.invalidate(incomeSourcesProvider);
}

/// How screens retry a failed load before showing the error with a Retry
/// button. Riverpod's default retries every error 10 times over about 40
/// seconds, so a rejected request (such as a 4xx) or a server that is down
/// kept screens on a spinner instead of saying what went wrong. Only a lost
/// connection or a server error (5xx) is retried, twice, after 1 and 2 seconds.
Duration? budgeeRetry(int retryCount, Object error) {
  if (retryCount >= 2) return null;
  if (error is! ApiFailure) return null;
  final transient = error.status == 0 || error.status >= 500;
  if (!transient) return null;
  return Duration(seconds: 1 << retryCount);
}
