import 'dart:convert';

import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/authentication.dart';
import 'package:budgee_app/core/secure_session_storage.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:supabase_flutter/supabase_flutter.dart';

Map<String, dynamic> sessionJson(String id, {bool expired = false}) {
  String encode(Object data) =>
      base64Url.encode(utf8.encode(jsonEncode(data))).replaceAll('=', '');
  final expiry =
      DateTime.now().millisecondsSinceEpoch ~/ 1000 + (expired ? -60 : 3600);
  return {
    'access_token':
        '${encode({'alg': 'test'})}.${encode({'sub': id, 'exp': expiry})}.test',
    'refresh_token': 'refresh-$id',
    'token_type': 'bearer',
    'expires_in': 3600,
    'user': {
      'id': id,
      'aud': 'authenticated',
      'role': 'authenticated',
      'created_at': '2026-01-01T00:00:00Z',
      'email_confirmed_at': '2026-01-01T00:00:00Z',
    },
  };
}

Future<void> flushEvents() async {
  for (var i = 0; i < 12; i++) {
    await Future<void>.delayed(Duration.zero);
  }
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  setUp(() => FlutterSecureStorage.setMockInitialValues({}));

  test('only the exact PKCE callback is accepted', () {
    expect(
      isAuthCallback(Uri.parse('${Authentication.callbackUrl}?code=valid')),
      true,
    );
    for (final suffix in [
      '?error=access_denied&error_code=otp_expired',
      '#error=access_denied&error_code=otp_expired&error_description=Expired',
      '#error=access_denied&error_code=otp_expired&error_description=Expired&sb=browser-marker',
      '?error=access_denied&error_code=otp_expired#error=access_denied&error_code=otp_expired&sb=',
      '#error_description=Expired',
    ]) {
      expect(
        isAuthCallback(Uri.parse('${Authentication.callbackUrl}$suffix')),
        true,
        reason: suffix,
      );
    }
    for (final link in [
      'https://example.test?code=valid',
      'com.other://auth-callback?code=valid',
      'com.techcoeur.budgee://other?code=valid',
      '${Authentication.callbackUrl}/other?code=valid',
      '${Authentication.callbackUrl}#access_token=secret',
      '${Authentication.callbackUrl}?code=a&code=b',
      '${Authentication.callbackUrl}?code=',
      '${Authentication.callbackUrl}?code=a&access_token=secret',
      '${Authentication.callbackUrl}#error=expired&access_token=secret',
      '${Authentication.callbackUrl}#error=expired&refresh_token=secret',
      '${Authentication.callbackUrl}#code=implicit-code',
      '${Authentication.callbackUrl}#error=one&error=two',
      '${Authentication.callbackUrl}?code=a#error=expired',
      '${Authentication.callbackUrl}#error=',
      '${Authentication.callbackUrl}#sb=browser-marker',
      '${Authentication.callbackUrl}#error=&sb=browser-marker',
      '${Authentication.callbackUrl}#error=expired&sb=a&sb=b',
      '${Authentication.callbackUrl}#error=expired&sb=marker&access_token=secret',
      '${Authentication.callbackUrl}?access_token=secret#error=expired&sb=',
      '${Authentication.callbackUrl}?error=expired#error=expired&refresh_token=secret',
      '${Authentication.callbackUrl}?sb=marker#sb=marker',
      Authentication.callbackUrl,
    ]) {
      expect(isAuthCallback(Uri.parse(link)), false, reason: link);
    }
  });

  test('web recovery accepts only its own HTTPS callback and PKCE code', () {
    final origin = Uri.parse('https://preview.budgee.pages.dev/');
    expect(
      isAuthCallback(
        Uri.parse('https://preview.budgee.pages.dev/auth-callback?code=valid'),
        webOrigin: origin,
      ),
      true,
    );
    expect(
      isAuthCallback(
        Uri.parse(
          'https://preview.budgee.pages.dev/auth-callback#error=access_denied&error_code=otp_expired',
        ),
        webOrigin: origin,
      ),
      true,
    );
    for (final url in [
      'https://other.pages.dev/auth-callback?code=valid',
      'http://preview.budgee.pages.dev/auth-callback?code=valid',
      'https://preview.budgee.pages.dev/other?code=valid',
      'https://preview.budgee.pages.dev/auth-callback?code=valid&access_token=secret',
      'https://preview.budgee.pages.dev/auth-callback#access_token=secret',
    ]) {
      expect(
        isAuthCallback(Uri.parse(url), webOrigin: origin),
        false,
        reason: url,
      );
    }
  });

  test('used-link fragment errors replace stale notices without exchanging credentials', () async {
    var requests = 0;
    final client = SupabaseClient(
      'https://example.test',
      'publishable-test',
      authOptions: const AuthClientOptions(
        autoRefreshToken: false,
        authFlowType: AuthFlowType.pkce,
      ),
      httpClient: MockClient((_) async {
        requests++;
        return http.Response('{}', 200);
      }),
    );
    final container = ProviderContainer(
      overrides: [supabaseProvider.overrideWithValue(client)],
    );
    addTearDown(() async {
      container.dispose();
      await client.dispose();
    });
    final auth = container.read(authenticationProvider.notifier);
    await flushEvents();
    await auth.signOut(notice: 'Password updated.');
    final epoch = container.read(authenticationProvider).epoch;
    final before = requests;
    final link = Uri.parse(
      '${Authentication.callbackUrl}?error=access_denied&error_code=otp_expired#error=access_denied&error_code=otp_expired&error_description=PRIVATE_PROVIDER_DETAIL&sb=',
    );
    expect(isAuthCallback(link), true);
    try {
      await client.auth.getSessionFromUrl(link);
      fail('Expected the SDK to reject the used/expired link.');
    } on AuthException catch (error, stack) {
      // Same error forwarding used by the locked Flutter SDK link adapter.
      // ignore: invalid_use_of_internal_member
      client.auth.notifyException(error, stack);
    }
    await flushEvents();
    final state = container.read(authenticationProvider);
    expect(state.notice, contains('request a new link'));
    expect(state.notice, isNot(contains('PRIVATE_PROVIDER_DETAIL')));
    expect(state.epoch, greaterThan(epoch));
    expect(state.canAccessMoney, false);
    expect(client.auth.currentSession, isNull);
    expect(requests, before);
  });

  test(
    'PKCE verifiers and sessions use separate secure project namespaces',
    () async {
      const first = SecurePkceStorage('project-a'),
          other = SecurePkceStorage('project-b');
      await first.setItem(key: 'code-verifier', value: 'private-verifier');
      expect(await first.getItem(key: 'code-verifier'), 'private-verifier');
      expect(await other.getItem(key: 'code-verifier'), isNull);
      await const SecureSessionStorage('project-a')
          .persistSession('private-session');
      await first.removeItem(key: 'code-verifier');
      expect(await first.getItem(key: 'code-verifier'), isNull);
      expect(
        await const SecureSessionStorage('project-a').accessToken(),
        'private-session',
      );
    },
  );

  test('reset exchanges PKCE code, blocks money, updates password then clears session', () async {
    final requests = <http.Request>[];
    final client = SupabaseClient(
      'https://example.test',
      'publishable-test',
      authOptions: const AuthClientOptions(
        autoRefreshToken: false,
        authFlowType: AuthFlowType.pkce,
        pkceAsyncStorage: SecurePkceStorage('example.test'),
      ),
      httpClient: MockClient((request) async {
        requests.add(request);
        if (request.url.path.endsWith('/token')) {
          return http.Response(jsonEncode(sessionJson('alice')), 200);
        }
        if (request.url.path.endsWith('/user')) {
          return http.Response(jsonEncode(sessionJson('alice')['user']), 200);
        }
        return http.Response('{}', 200);
      }),
    );
    final container = ProviderContainer(
      overrides: [supabaseProvider.overrideWithValue(client)],
    );
    addTearDown(() async {
      container.dispose();
      await client.dispose();
    });
    final auth = container.read(authenticationProvider.notifier);
    await flushEvents();
    await auth.requestReset('alice@example.test');
    final reset = requests.single;
    expect(
      reset.url.queryParameters['redirect_to'],
      Authentication.callbackUrl,
    );
    expect(jsonDecode(reset.body)['code_challenge_method'], 's256');
    await client.auth.exchangeCodeForSession('provider-code');
    await flushEvents();
    final recovering = container.read(authenticationProvider);
    expect(recovering.recovering, true);
    expect(recovering.canAccessMoney, false);
    expect(await auth.token(recovering.epoch), isNull);
    expect(
      await const FlutterSecureStorage().read(key: 'budgee.recovery.'),
      'true',
    );
    await auth.updatePassword('new-compliant-password');
    await flushEvents();
    expect(
      jsonDecode(
        requests.firstWhere((r) => r.method == 'PUT').body,
      )['password'],
      'new-compliant-password',
    );
    expect(client.auth.currentSession, isNull);
    expect(container.read(authenticationProvider).session, isNull);
    expect(
      container.read(authenticationProvider).notice,
      contains('Password updated'),
    );
    expect(
      await const FlutterSecureStorage().read(key: 'budgee.recovery.'),
      isNull,
    );
  });

  test('reset delivery failures do not disclose account existence', () async {
    final client = SupabaseClient(
      'https://example.test',
      'publishable-test',
      authOptions: const AuthClientOptions(
        autoRefreshToken: false,
        authFlowType: AuthFlowType.pkce,
        pkceAsyncStorage: SecurePkceStorage('example.test'),
      ),
      httpClient: MockClient(
        (_) async => http.Response('{"msg":"private account details"}', 422),
      ),
    );
    final container = ProviderContainer(
      overrides: [supabaseProvider.overrideWithValue(client)],
    );
    addTearDown(() async {
      container.dispose();
      await client.dispose();
    });
    final auth = container.read(authenticationProvider.notifier);
    await flushEvents();
    await expectLater(auth.requestReset('unknown@example.test'), completes);
    expect(container.read(authenticationProvider).session, isNull);
  });

  test(
    'rejected refresh removes access and never returns the expired token',
    () async {
      final client = SupabaseClient(
        'https://example.test',
        'publishable-test',
        authOptions: const AuthClientOptions(autoRefreshToken: false),
        httpClient: MockClient(
          (request) async => request.url.path.endsWith('/token')
              ? http.Response(
                  '{"msg":"Refresh token invalid","error_code":"refresh_token_not_found"}',
                  400,
                )
              : http.Response('{}', 200),
        ),
      );
      await client.auth.setInitialSession(
        jsonEncode(sessionJson('alice', expired: true)),
      );
      final container = ProviderContainer(
        overrides: [supabaseProvider.overrideWithValue(client)],
      );
      addTearDown(() async {
        container.dispose();
        await client.dispose();
      });
      final auth = container.read(authenticationProvider.notifier);
      await flushEvents();
      final epoch = container.read(authenticationProvider).epoch;
      expect(await auth.token(epoch), isNull);
      await flushEvents();
      expect(container.read(authenticationProvider).session, isNull);
      expect(auth.isCurrent(epoch), false);
    },
  );

  test('account switch invalidates old request identity and a late rejection cannot sign out B', () async {
    final client = SupabaseClient(
      'https://example.test',
      'publishable-test',
      authOptions: const AuthClientOptions(autoRefreshToken: false),
      httpClient: MockClient((_) async => http.Response('{}', 200)),
    );
    await client.auth.setInitialSession(jsonEncode(sessionJson('alice')));
    final container = ProviderContainer(
      overrides: [supabaseProvider.overrideWithValue(client)],
    );
    addTearDown(() async {
      container.dispose();
      await client.dispose();
    });
    final auth = container.read(authenticationProvider.notifier);
    await flushEvents();
    final epoch = container.read(authenticationProvider).epoch;
    await auth.signOut();
    await client.auth.setInitialSession(jsonEncode(sessionJson('bob')));
    await flushEvents();
    expect(await auth.token(epoch), isNull);
    await auth.reject(epoch);
    expect(container.read(authenticationProvider).session?.user.id, 'bob');
    expect(client.auth.currentSession?.user.id, 'bob');
  });

  test(
    'recovery gate survives provider restart with a restored session',
    () async {
      FlutterSecureStorage.setMockInitialValues({'budgee.recovery.': 'true'});
      final client = SupabaseClient(
        'https://example.test',
        'publishable-test',
        authOptions: const AuthClientOptions(autoRefreshToken: false),
      );
      await client.auth.setInitialSession(jsonEncode(sessionJson('alice')));
      final container = ProviderContainer(
        overrides: [supabaseProvider.overrideWithValue(client)],
      );
      addTearDown(() async {
        container.dispose();
        await client.dispose();
      });
      container.read(authenticationProvider);
      await flushEvents();
      expect(container.read(authenticationProvider).recovering, true);
      expect(container.read(authenticationProvider).canAccessMoney, false);
    },
  );

  group('BG-60 token-hash recovery link', () {
    const origin = 'https://budgee.example.test';
    final base = Uri.parse('$origin/');
    final good = Uri.parse(
      '$origin/auth-callback?token_hash=pkce_abc123DEF456&type=recovery',
    );

    test('accepts only the exact recovery shape on its own origin', () {
      expect(recoveryTokenHash(good, webOrigin: base), 'pkce_abc123DEF456');
      // Never handed to the SDK's PKCE/implicit detection.
      expect(isAuthCallback(good, webOrigin: base), false);
      for (final url in [
        'https://other.example.test/auth-callback?token_hash=abc12345&type=recovery',
        'http://budgee.example.test/auth-callback?token_hash=abc12345&type=recovery',
        '$origin/other?token_hash=abc12345&type=recovery',
        '$origin/auth-callback?token_hash=abc12345&type=signup',
        '$origin/auth-callback?token_hash=abc12345',
        '$origin/auth-callback?token_hash=abc12345&type=recovery&access_token=x',
        '$origin/auth-callback?token_hash=abc12345&token_hash=b&type=recovery',
        '$origin/auth-callback?token_hash=abc12345&type=recovery#access_token=x',
        '$origin/auth-callback?token_hash=short&type=recovery',
        '$origin/auth-callback?token_hash=bad%20hash%3Cx&type=recovery',
      ]) {
        expect(
          recoveryTokenHash(Uri.parse(url), webOrigin: base),
          isNull,
          reason: url,
        );
      }
    });

    (SupabaseClient, ProviderContainer, List<http.Request>) setUpClient(
      Uri launch,
      Future<http.Response> Function(http.Request) handler,
    ) {
      final requests = <http.Request>[];
      final client = SupabaseClient(
        'https://example.test',
        'publishable-test',
        authOptions: const AuthClientOptions(
          autoRefreshToken: false,
          authFlowType: AuthFlowType.pkce,
          pkceAsyncStorage: SecurePkceStorage('example.test'),
        ),
        httpClient: MockClient((request) {
          requests.add(request);
          return handler(request);
        }),
      );
      final container = ProviderContainer(
        overrides: [
          supabaseProvider.overrideWithValue(client),
          launchUriProvider.overrideWithValue(launch),
        ],
      );
      addTearDown(() async {
        container.dispose();
        await client.dispose();
      });
      return (client, container, requests);
    }

    test('fresh link opened in another browser verifies on tap, no PKCE verifier needed, then updates password', () async {
      // The isolated browser has no stored code verifier (installed PWA
      // asked for the email; Gmail opened the link elsewhere).
      final (client, container, requests) = setUpClient(
        Uri.parse(
          '${Authentication.callbackUrl}?token_hash=pkce_abc123DEF456&type=recovery',
        ),
        (request) async {
          if (request.url.path.endsWith('/verify')) {
            return http.Response(jsonEncode(sessionJson('alice')), 200);
          }
          if (request.url.path.endsWith('/user')) {
            return http.Response(jsonEncode(sessionJson('alice')['user']), 200);
          }
          return http.Response('{}', 200);
        },
      );
      final auth = container.read(authenticationProvider.notifier);
      await flushEvents();
      var state = container.read(authenticationProvider);
      expect(state.recoveryLinkPending, true);
      expect(state.canAccessMoney, false);
      expect(requests, isEmpty, reason: 'nothing is spent before the tap');

      await auth.openRecoveryLink();
      await flushEvents();
      final verify = requests.single;
      final body = jsonDecode(verify.body) as Map<String, dynamic>;
      expect(body['token_hash'], 'pkce_abc123DEF456');
      expect(body['type'], 'recovery');
      state = container.read(authenticationProvider);
      expect(state.recoveryLinkPending, false);
      expect(state.recovering, true);
      expect(state.canAccessMoney, false);

      await auth.updatePassword('new-compliant-password');
      await flushEvents();
      expect(
        jsonDecode(
          requests.firstWhere((r) => r.method == 'PUT').body,
        )['password'],
        'new-compliant-password',
      );
      expect(client.auth.currentSession, isNull);
      expect(
        container.read(authenticationProvider).notice,
        contains('Password updated'),
      );
      // A second tap cannot reuse the dropped token.
      await expectLater(auth.openRecoveryLink(), throwsA(isA<ApiFailure>()));
    });

    test('expired or used link permits no password change and explains how to get a new one', () async {
      final (client, container, requests) = setUpClient(
        Uri.parse(
          '${Authentication.callbackUrl}?token_hash=pkce_abc123DEF456&type=recovery',
        ),
        (_) async => http.Response(
          '{"code":403,"error_code":"otp_expired","msg":"PRIVATE_PROVIDER_DETAIL"}',
          403,
        ),
      );
      final auth = container.read(authenticationProvider.notifier);
      await flushEvents();
      await expectLater(auth.openRecoveryLink(), throwsA(isA<AuthException>()));
      await flushEvents();
      final state = container.read(authenticationProvider);
      expect(state.recoveryLinkPending, false);
      expect(state.recovering, false);
      expect(state.session, isNull);
      expect(state.notice, contains('expired, was already used'));
      expect(state.notice, contains('request a new link'));
      expect(state.notice, isNot(contains('PRIVATE')));
      await expectLater(
        auth.updatePassword('new-compliant-password'),
        throwsA(isA<ApiFailure>()),
      );
      expect(requests.where((r) => r.method == 'PUT'), isEmpty);
      expect(client.auth.currentSession, isNull);
    });

    test('offline tap keeps the link for a retry', () async {
      var offline = true;
      final (_, container, _) = setUpClient(
        Uri.parse(
          '${Authentication.callbackUrl}?token_hash=pkce_abc123DEF456&type=recovery',
        ),
        (request) async {
          if (offline) throw http.ClientException('offline');
          return http.Response(jsonEncode(sessionJson('alice')), 200);
        },
      );
      final auth = container.read(authenticationProvider.notifier);
      await flushEvents();
      await expectLater(
        auth.openRecoveryLink(),
        throwsA(isA<AuthRetryableFetchException>()),
      );
      expect(container.read(authenticationProvider).recoveryLinkPending, true);
      offline = false;
      await auth.openRecoveryLink();
      await flushEvents();
      expect(container.read(authenticationProvider).recovering, true);
    });
  });

  test(
    'a PKCE link opened without its verifier says to request a new link',
    () {
      expect(
        Authentication.linkFailureNotice(
          AuthException('Code verifier could not be found in local storage.'),
        ),
        contains('different browser or app'),
      );
      expect(
        Authentication.linkFailureNotice(
          AuthException(
            'Email link is invalid or has expired',
            statusCode: 'otp_expired',
            code: 'access_denied',
          ),
        ),
        contains('expired'),
      );
    },
  );
}
