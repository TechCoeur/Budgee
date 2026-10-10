import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:supabase_flutter/supabase_flutter.dart';

import 'api_client.dart';
import 'config.dart';
import 'request_keys.dart';

final supabaseProvider = Provider<SupabaseClient>(
  (ref) => Supabase.instance.client,
);
final sessionProvider = StreamProvider<Session?>((ref) async* {
  final auth = ref.watch(supabaseProvider).auth;
  yield auth.currentSession;
  yield* auth.onAuthStateChange.map((state) => state.session);
});
final apiProvider = Provider.autoDispose<ApiClient>((ref) {
  ref.watch(sessionProvider.select((session) => session.value?.user.id));
  final auth = ref.read(supabaseProvider).auth;
  final client = ApiClient(
    AppConfig.apiUrl,
    () async {
      var session = auth.currentSession;
      if (session?.isExpired ?? false) {
        session = (await auth.refreshSession()).session;
      }
      return session?.accessToken;
    },
    requestKeys: SecureRequestKeys(
      '${Uri.parse(AppConfig.supabaseUrl).host}.${auth.currentSession?.user.id}',
    ),
  );
  ref.onDispose(client.close);
  return client;
});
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
final forecastProvider = FutureProvider.autoDispose<Map<String, dynamic>>(
  (ref) async =>
      await ref.watch(apiProvider).get('/plans/current')
          as Map<String, dynamic>,
);
final recordsProvider = FutureProvider.autoDispose
    .family<List<dynamic>, String>(
      (ref, path) async =>
          await ref.watch(apiProvider).get(path) as List<dynamic>,
    );

void refreshFinancials(WidgetRef ref) {
  ref.invalidate(walletProvider);
  ref.invalidate(forecastProvider);
  ref.invalidate(recordsProvider);
}
