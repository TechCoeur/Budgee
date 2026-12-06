import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:supabase_flutter/supabase_flutter.dart';

import 'api_client.dart';
import 'browser_location.dart';
import 'config.dart';
import 'secure_session_storage.dart';

final supabaseProvider = Provider<SupabaseClient>(
  (ref) => Supabase.instance.client,
);
final authenticationProvider = NotifierProvider<Authentication, AuthSnapshot>(
  Authentication.new,
);

/// The address the web app was opened at. Overridden in tests.
final launchUriProvider = Provider<Uri?>((ref) => kIsWeb ? Uri.base : null);

class AuthSnapshot {
  const AuthSnapshot({
    this.session,
    this.recovering = false,
    this.epoch = 0,
    this.initializing = false,
    this.storageFailed = false,
    this.notice,
    this.recoveryLinkPending = false,
  });
  final Session? session;
  final bool recovering, initializing, storageFailed;

  /// A recovery email link was opened and waits for the user to continue.
  /// Its one-time token is held only in memory by [Authentication].
  final bool recoveryLinkPending;
  final int epoch;
  final String? notice;
  bool get canAccessMoney =>
      !initializing &&
      !storageFailed &&
      !recovering &&
      !recoveryLinkPending &&
      session != null;
}

bool _isCallbackAddress(Uri uri, Uri? origin) {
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
  return addressMatches && uri.userInfo.isEmpty;
}

/// BG-60: the recovery email links to the app's callback with the provider's
/// one-time `token_hash` (Supabase's token-hash flow). Unlike a PKCE code it
/// needs no verifier saved by the browser that asked for the email, so the
/// link works when Gmail opens it outside the installed PWA. Returns the hash
/// only for the exact `?token_hash=…&type=recovery` shape.
String? recoveryTokenHash(Uri uri, {Uri? webOrigin}) {
  final origin = webOrigin ?? (kIsWeb ? Uri.base : null);
  if (!_isCallbackAddress(uri, origin) || uri.fragment.isNotEmpty) return null;
  try {
    final query = uri.queryParametersAll;
    if (query.length != 2 ||
        query['type']?.length != 1 ||
        query['type']!.single != 'recovery' ||
        query['token_hash']?.length != 1) {
      return null;
    }
    final hash = query['token_hash']!.single;
    return RegExp(r'^[A-Za-z0-9_-]{8,256}$').hasMatch(hash) ? hash : null;
  } on FormatException {
    return null;
  }
}

/// Accept PKCE codes and provider error-only callbacks at this exact address.
/// Supabase returns expired/used-link errors in fragments. Session-token
/// fragments remain forbidden; errors must never become an implicit login.
bool isAuthCallback(Uri uri, {Uri? webOrigin}) {
  final origin = webOrigin ?? (kIsWeb ? Uri.base : null);
  if (!_isCallbackAddress(uri, origin)) return false;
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
  static const linkUnusable =
      'This recovery link has expired, was already used or is not valid. '
      'To request a new link, enter your email and tap Forgot password?';
  static const linkOtherBrowser =
      'This link was opened in a different browser or app from the one that '
      'asked for it. To request a new link, enter your email and tap Forgot password?';
  static const linkUnverified =
      'Could not verify your session or recovery link. Check your connection or request a new link.';

  /// Safe, actionable text for a failed email link. Provider details are
  /// never shown.
  static String linkFailureNotice(Object error) {
    if (error is AuthRetryableFetchException) return linkUnverified;
    if (error is AuthException) {
      final codes = {error.code, error.statusCode};
      if (codes.contains('otp_expired') ||
          codes.contains('flow_state_expired') ||
          codes.contains('flow_state_not_found') ||
          codes.contains('access_denied') ||
          error.statusCode == '403') {
        return linkUnusable;
      }
      if (error.message.startsWith('Code verifier could not be found')) {
        return linkOtherBrowser;
      }
    }
    return linkUnverified;
  }

  final _storage = const FlutterSecureStorage();
  late SupabaseClient _client;
  StreamSubscription<AuthState>? _subscription;
  Future<void> _storageQueue = Future.value();
  bool _disposed = false;
  bool _signingOut = false;
  String? _recoveryTokenHash;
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
    final launch = ref.read(launchUriProvider);
    final hash = launch == null ? null : recoveryTokenHash(launch);
    if (hash != null) {
      // Nothing is sent until the user taps Continue, so link scanners that
      // open the page cannot spend the one-time token.
      _recoveryTokenHash = hash;
      replaceBrowserLocation('/');
    }
    try {
      final recovering = await _storage.read(key: _recoveryKey) == 'true';
      if (_disposed) return;
      state = AuthSnapshot(
        epoch: state.epoch + 1,
        session: _client.auth.currentSession,
        recovering: recovering && _client.auth.currentSession != null,
        recoveryLinkPending: _recoveryTokenHash != null,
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
            recoveryLinkPending: state.recoveryLinkPending,
            notice: linkFailureNotice(error),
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
      recoveryLinkPending: _recoveryTokenHash != null,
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

  /// Verifies the recovery link's one-time token after the user taps
  /// Continue. On success the provider emits a password-recovery session
  /// and the new-password form opens. A network failure keeps the link for
  /// a retry; any provider rejection drops it and returns to sign in.
  Future<void> openRecoveryLink() async {
    final hash = _recoveryTokenHash;
    if (hash == null) throw const ApiFailure(linkUnusable);
    try {
      await _client.auth.verifyOTP(type: OtpType.recovery, tokenHash: hash);
    } on AuthRetryableFetchException catch (error) {
      if (error.statusCode == null) rethrow;
      _dropRecoveryLink(linkUnverified);
      rethrow;
    } on AuthException catch (error) {
      _dropRecoveryLink(linkFailureNotice(error));
      rethrow;
    }
    _recoveryTokenHash = null;
    if (_disposed) return;
    state = AuthSnapshot(
      session: state.session,
      recovering: state.recovering,
      epoch: state.epoch,
      storageFailed: state.storageFailed,
      notice: state.notice,
    );
  }

  void cancelRecoveryLink() => _dropRecoveryLink(null);

  void _dropRecoveryLink(String? notice) {
    _recoveryTokenHash = null;
    if (_disposed) return;
    state = AuthSnapshot(
      session: state.session,
      recovering: state.recovering,
      epoch: state.epoch + 1,
      storageFailed: state.storageFailed,
      notice: notice,
    );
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
