import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/features/authentication/email_code_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

class CodeApi extends ApiClient {
  CodeApi() : super('https://example.test', () async => 'test');
  final writes = <String, Map<String, dynamic>>{};
  ApiFailure? sendFailure;
  ApiFailure? verifyFailure;

  @override
  Future<dynamic> write(
    String path,
    Map<String, dynamic> body, {
    String method = 'POST',
  }) async {
    writes[path] = body;
    if (path.endsWith('/send')) {
      if (sendFailure != null) throw sendFailure!;
      return {
        'sentTo': 'j***@example.test',
        'expiresInSeconds': 600,
        'resendAfterSeconds': 60,
      };
    }
    if (verifyFailure != null) throw verifyFailure!;
    return {'expiresAt': '2026-12-20T00:00:00Z'};
  }
}

Future<CodeApi> pump(WidgetTester tester, CodeApi api) async {
  await tester.pumpWidget(
    ProviderScope(
      overrides: [apiProvider.overrideWith((ref) => api)],
      child: const MaterialApp(
        home: EmailCodeScreen(email: 'j***@example.test'),
      ),
    ),
  );
  await tester.pump();
  await tester.pump();
  return api;
}

void main() {
  testWidgets('sends a code on open, then verifies the typed code', (
    tester,
  ) async {
    final api = await pump(tester, CodeApi());
    expect(api.writes.keys, contains('/security/mfa/email/send'));
    expect(find.textContaining('We sent a 6-digit code to j***'), findsOne);
    expect(find.text('Send a new code in 60s'), findsOne);

    await tester.enterText(find.byKey(const Key('email-code')), '12a3456789');
    expect(find.text('123456'), findsOne);
    await tester.tap(find.text('Continue'));
    await tester.pump();
    expect(api.writes['/security/mfa/email/verify'], {'code': '123456'});
    await tester.pump(const Duration(seconds: 61));
  });

  testWidgets('shows how many tries are left and clears an expired code', (
    tester,
  ) async {
    final api = CodeApi()
      ..verifyFailure = const ApiFailure(
        'That code is not right. 4 tries left.',
        status: 400,
        code: 'CODE_INVALID',
      );
    await pump(tester, api);
    await tester.enterText(find.byKey(const Key('email-code')), '000000');
    await tester.tap(find.text('Continue'));
    await tester.pump();
    expect(find.text('That code is not right. 4 tries left.'), findsOne);
    expect(find.text('000000'), findsOne);

    api.verifyFailure = const ApiFailure(
      'Too many wrong codes. Ask for a new one.',
      status: 400,
      code: 'CODE_EXPIRED',
    );
    await tester.tap(find.text('Continue'));
    await tester.pump();
    expect(find.text('Too many wrong codes. Ask for a new one.'), findsOne);
    expect(find.text('000000'), findsNothing);
    await tester.pump(const Duration(seconds: 61));
  });

  testWidgets('a code sent moments ago (after a reload) still counts', (
    tester,
  ) async {
    final api = CodeApi()
      ..sendFailure = const ApiFailure(
        'Wait 42 seconds before asking for another code.',
        status: 429,
        code: 'CODE_RESEND_WAIT',
      );
    await pump(tester, api);
    expect(find.text('Send a new code in 42s'), findsOne);
    expect(find.textContaining('We sent a 6-digit code'), findsOne);
    await tester.pump(const Duration(seconds: 43));
    expect(find.text('Send a new code'), findsOne);
  });

  test('the 15-day limit ends the sign-in with the server message', () async {
    String? ended;
    var unauthorized = false;
    final client = ApiClient(
      'https://example.test',
      () async => 'token',
      client: MockClient(
        (request) async => http.Response(
          '{"error":{"code":"SESSION_EXPIRED","message":"Sign in again."}}',
          401,
        ),
      ),
      onUnauthorized: () async => unauthorized = true,
      onSessionExpired: (message) async => ended = message,
    );
    await expectLater(
      client.get('/me'),
      throwsA(
        isA<ApiFailure>()
            .having((e) => e.code, 'code', 'SESSION_EXPIRED')
            .having((e) => e.status, 'status', 401),
      ),
    );
    expect(ended, 'Sign in again.');
    expect(unauthorized, isFalse);
    client.close();
  });

  test(
    'a missing second factor asks the app to show the code screen',
    () async {
      var asked = 0;
      final client = ApiClient(
        'https://example.test',
        () async => 'token',
        client: MockClient(
          (request) async => http.Response(
            '{"error":{"code":"MFA_REQUIRED","message":"Enter the code."}}',
            403,
          ),
        ),
        onSecondFactorRequired: () => asked++,
      );
      await expectLater(client.get('/me'), throwsA(isA<ApiFailure>()));
      expect(asked, 1);
      client.close();
    },
  );
}
