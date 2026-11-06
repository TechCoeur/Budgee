import 'dart:async';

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

/// Only this exact callback can reach the SDK's PKCE exchange. Raw tokens in
/// fragments are deliberately refused; the verifier remains in secure storage.
bool isAuthCallback(Uri uri) =>
    uri.scheme == 'com.techcoeur.budgee' &&
    uri.host == 'auth-callback' &&
    uri.path.isEmpty &&
    uri.userInfo.isEmpty &&
    !uri.hasPort &&
    uri.fragment.isEmpty &&
    (uri.queryParametersAll['code']?.length == 1 ||
        uri.queryParameters.containsKey('error') ||
        uri.queryParameters.containsKey('error_code'));

class Authentication extends Notifier<AuthSnapshot> {
  static const callbackUrl = 'com.techcoeur.budgee://auth-callback';
  static const resetNotice =
      'If an account can receive a reset email, a link will arrive shortly. Open it on this device.';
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
            epoch: state.epoch,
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

  Future<void> reject(int epoch) async {
    if (isCurrent(epoch)) {
      await signOut(notice: 'Your session ended. Please sign in again.');
    }
  }
}
