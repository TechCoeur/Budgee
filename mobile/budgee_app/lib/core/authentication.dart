import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:supabase_flutter/supabase_flutter.dart';

import 'api_client.dart';
import 'config.dart';
import 'secure_session_storage.dart';

final supabaseProvider = Provider<SupabaseClient>(
  (ref) => Supabase.instance.client,
);
final authenticationProvider = NotifierProvider<Authentication, AuthSnapshot>(
  Authentication.new,
);

class AuthSnapshot {
  const AuthSnapshot({
    this.session,
    this.recovering = false,
    this.epoch = 0,
    this.initializing = false,
    this.storageFailed = false,
    this.notice,
  });
  final Session? session;
  final bool recovering, initializing, storageFailed;
  final int epoch;
  final String? notice;
  bool get canAccessMoney =>
      !initializing && !storageFailed && !recovering && session != null;
}

/// Accept PKCE codes and provider error-only callbacks at this exact address.
/// Supabase returns expired/used-link errors in fragments. Session-token
/// fragments remain forbidden; errors must never become an implicit login.
bool isAuthCallback(Uri uri, {Uri? webOrigin}) {
  final origin = webOrigin ?? (kIsWeb ? Uri.base : null);
  final addressMatches = origin == null
      ? uri.scheme == 'com.techcoeur.budgee' &&
            uri.host == 'auth-callback' &&
            uri.path.isEmpty &&
            !uri.hasPort
      : uri.scheme == 'https' &&
            origin.scheme == 'https' &&
            uri.host == origin.host &&
            uri.port == origin.port &&
            uri.path == '/auth-callback';
  if (!addressMatches ||
      uri.userInfo.isNotEmpty ||
      (origin == null && uri.hasPort)) {
    return false;
  }
  try {
    final query = uri.queryParametersAll;
    if (uri.fragment.isEmpty &&
        query.length == 1 &&
        query['code']?.length == 1 &&
        query['code']!.single.isNotEmpty) {
      return true;
    }
    final fragment = uri.fragment.isEmpty
        ? const <String, List<String>>{}
        : Uri(query: uri.fragment).queryParametersAll;
    // Supabase's browser redirect may add its `sb` marker to an error fragment.
    // It cannot identify an error by itself or enable an implicit token login.
    const errorFields = {'error', 'error_code', 'error_description'};
    const allowed = {...errorFields, 'sb'};
    // PKCE error redirects can repeat the error fields in query and fragment.
    // Validate each component before letting the SDK parse the provider error.
    final parts = [query, fragment];
    return parts.every(
          (part) =>
              part.keys.every(allowed.contains) &&
              part.values.every((values) => values.length == 1),
        ) &&
        errorFields.any(
          (key) => parts.any((part) => part[key]?.single.isNotEmpty ?? false),
        );
  } on FormatException {
    return false;
  }
}

/// The reset request never reached the provider (offline or DNS failure).
class ResetUnreachable implements Exception {
  const ResetUnreachable();
}

class Authentication extends Notifier<AuthSnapshot> {
  static String get callbackUrl => kIsWeb
      ? Uri.base
            .replace(path: '/auth-callback', query: null, fragment: null)
            .toString()
      : 'com.techcoeur.budgee://auth-callback';
  static const resetNotice =
      'If an account can receive a reset email, a link will arrive shortly. '
      'Check Spam or All Mail if it is not in your inbox, then open it on this device.';
  static const resetUnreachable =
      'Could not reach the sign-in service. Check your connection and try again.';
  final _storage = const FlutterSecureStorage();
  late SupabaseClient _client;
  StreamSubscription<AuthState>? _subscription;
  Future<void> _storageQueue = Future.value();
  bool _disposed = false;
  bool _signingOut = false;
  String get _recoveryKey =>
      'budgee.recovery.${Uri.parse(AppConfig.supabaseUrl).host}';

  @override
  AuthSnapshot build() {
    _client = ref.read(supabaseProvider);
    ref.onDispose(() {
      _disposed = true;
      unawaited(_subscription?.cancel());
    });
    unawaited(_start());
    return const AuthSnapshot(initializing: true);
  }

  Future<void> _start() async {
    try {
      final recovering = await _storage.read(key: _recoveryKey) == 'true';
      if (_disposed) return;
      state = AuthSnapshot(
        epoch: state.epoch + 1,
        session: _client.auth.currentSession,
        recovering: recovering && _client.auth.currentSession != null,
      );
      // The SDK replays startup events, including a cold-start recovery link.
      _subscription = _client.auth.onAuthStateChange.listen(
        _onAuth,
        onError: (Object error, StackTrace stack) {
          if (_disposed) return;
          state = AuthSnapshot(
            session: state.session,
            recovering: state.recovering,
            // Replace a signed-out form's stale local delivery/success notice.
            epoch: state.epoch + (state.session == null ? 1 : 0),
            storageFailed: state.storageFailed,
            notice: 'Could not verify your session or recovery link. Check your connection or request a new link.',
          );
        },
      );
    } catch (_) {
      if (!_disposed) state = const AuthSnapshot(storageFailed: true);
    }
  }

  void _onAuth(AuthState event) {
    if (_disposed) return;
    final session = event.session;
    final changedUser = state.session?.user.id != session?.user.id;
    final recovering =
        session != null &&
        (event.event == AuthChangeEvent.passwordRecovery ||
            (!changedUser && state.recovering));
    final reset =
        changedUser ||
        recovering != state.recovering ||
        event.event == AuthChangeEvent.signedOut;
    state = AuthSnapshot(
      session: session,
      recovering: recovering,
      epoch: state.epoch + (reset ? 1 : 0),
      storageFailed: state.storageFailed,
      initializing: _signingOut,
      notice: session == null ? state.notice : null,
    );
    _storageQueue = _storageQueue.then((_) async {
      try {
        if (recovering) {
          await _storage.write(key: _recoveryKey, value: 'true');
        } else {
          await _storage.delete(key: _recoveryKey);
        }
      } catch (_) {
        if (!_disposed) {
          state = AuthSnapshot(
            session: state.session,
            recovering: state.recovering,
            epoch: state.epoch + 1,
            storageFailed: true,
          );
        }
      }
    });
  }

  Future<void> signIn(String email, String password) async {
    await _client.auth.signInWithPassword(email: email, password: password);
  }

  Future<void> register(String email, String password) async {
    await _client.auth.signUp(
      email: email,
      password: password,
      emailRedirectTo: callbackUrl,
    );
  }

  Future<void> requestReset(String email) async {
    try {
      await _client.auth.resetPasswordForEmail(email, redirectTo: callbackUrl);
    } on AuthRetryableFetchException catch (error) {
      // A request that never got a response says nothing about the account,
      // so the user can safely be told to retry. Any provider response is
      // treated as accepted below.
      if (error.statusCode == null) throw const ResetUnreachable();
    } catch (_) {
      // Deliberately identical for unknown accounts, quotas and delivery errors.
    }
  }

  Future<void> updatePassword(String password) async {
    if (!state.recovering || state.session == null) {
      throw const ApiFailure('Request a new recovery link.');
    }
    final epoch = state.epoch;
    await _client.auth.updateUser(UserAttributes(password: password));
    if (!_disposed && state.epoch == epoch) {
      await signOut(
        notice: 'Password updated. Sign in with your new password.',
      );
    }
  }

  Future<void> signOut({String? notice}) async {
    if (_signingOut) return;
    _signingOut = true;
    state = AuthSnapshot(
      epoch: state.epoch + 1,
      initializing: true,
      notice: notice,
    );
    var storageFailed = false;
    try {
      await _client.auth
          .signOut(scope: SignOutScope.local)
          .timeout(const Duration(seconds: 10));
    } catch (_) {
      // The SDK removes its local session before contacting the provider.
    }
    try {
      await SecureSessionStorage(Uri.parse(AppConfig.supabaseUrl).host)
          .removePersistedSession();
      await _storageQueue;
      await _storage.delete(key: _recoveryKey);
    } catch (_) {
      storageFailed = true;
    }
    _signingOut = false;
    if (!_disposed) {
      state = AuthSnapshot(
        epoch: state.epoch + 1,
        notice: notice,
        storageFailed: storageFailed,
      );
    }
  }

  bool isCurrent(int epoch) =>
      !_disposed && state.epoch == epoch && state.canAccessMoney;

  Future<String?> token(int epoch) async {
    if (!isCurrent(epoch)) return null;
    try {
      var session = _client.auth.currentSession;
      if (session?.isExpired ?? false) {
        session = (await _client.auth.refreshSession()).session;
      }
      return isCurrent(epoch) ? session?.accessToken : null;
    } on AuthRetryableFetchException {
      throw const ApiFailure(
        'Could not verify your session. Check your connection and retry.',
      );
    } on AuthException {
      await reject(epoch);
      return null;
    }
  }

  Future<void> reject(int epoch, {String? notice}) async {
    if (isCurrent(epoch)) {
      await signOut(
        notice: notice ?? 'Your session ended. Please sign in again.',
      );
    }
  }
}
