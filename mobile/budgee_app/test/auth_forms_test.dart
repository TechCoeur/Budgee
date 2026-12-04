import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/authentication.dart';
import 'package:budgee_app/core/secure_session_storage.dart';
import 'package:budgee_app/features/authentication/auth_messages.dart';
import 'package:budgee_app/features/authentication/login_screen.dart';
import 'package:budgee_app/features/authentication/recovery_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:supabase_flutter/supabase_flutter.dart';

class FailingAuthentication extends Authentication {
  FailingAuthentication(this.failure);
  final Object? failure;
  Object? resetFailure;
  final passwords = <String>[];
  @override
  AuthSnapshot build() => const AuthSnapshot();
  @override
  Future<void> signIn(String email, String password) async {
    passwords.add(password);
    if (failure != null) throw failure!;
  }

  @override
  Future<void> register(String email, String password) async {
    if (failure != null) throw failure!;
  }

  @override
  Future<void> updatePassword(String password) async {
    passwords.add(password);
    if (failure != null) throw failure!;
  }

  @override
  Future<void> requestReset(String email) async {
    if (resetFailure != null) throw resetFailure!;
  }
}

Future<FailingAuthentication> pumpScreen(
  WidgetTester tester,
  Widget screen, {
  Object? failure,
}) async {
  final auth = FailingAuthentication(failure);
  await tester.pumpWidget(
    ProviderScope(
      overrides: [authenticationProvider.overrideWith(() => auth)],
      child: MaterialApp(home: screen),
    ),
  );
  await tester.pumpAndSettle();
  return auth;
}

EditableText editable(WidgetTester tester, String label) => tester.widget(
  find.descendant(
    of: find.widgetWithText(TextFormField, label),
    matching: find.byType(EditableText),
  ),
);

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  setUp(() => FlutterSecureStorage.setMockInitialValues({}));

  group('BG-51 show/hide password', () {
    testWidgets(
      'sign-in password starts hidden and toggles without losing text',
      (tester) async {
        final auth = await pumpScreen(tester, const LoginScreen());
        await tester.enterText(
          find.widgetWithText(TextFormField, 'Email'),
          'alice@example.test',
        );
        await tester.enterText(
          find.widgetWithText(TextFormField, 'Password'),
          'correct horse battery',
        );
        expect(editable(tester, 'Password').obscureText, isTrue);
        expect(find.byTooltip('Show password'), findsOneWidget);

        await tester.tap(find.byTooltip('Show password'));
        await tester.pumpAndSettle();
        expect(editable(tester, 'Password').obscureText, isFalse);
        expect(find.byTooltip('Hide password'), findsOneWidget);
        expect(find.text('correct horse battery'), findsOneWidget);
        // Toggling never submits the form.
        expect(auth.passwords, isEmpty);

        await tester.tap(find.byTooltip('Hide password'));
        await tester.pumpAndSettle();
        expect(editable(tester, 'Password').obscureText, isTrue);
      },
    );

    testWidgets('screen readers hear the toggle state', (tester) async {
      final semantics = tester.ensureSemantics();
      await pumpScreen(tester, const LoginScreen());
      expect(find.bySemanticsLabel(RegExp('^Show password')), findsOneWidget);
      await tester.tap(find.byTooltip('Show password'));
      await tester.pumpAndSettle();
      expect(find.bySemanticsLabel(RegExp('^Hide password')), findsOneWidget);
      semantics.dispose();
    });

    testWidgets('recovery fields toggle independently and still must match', (
      tester,
    ) async {
      final auth = await pumpScreen(tester, const RecoveryScreen());
      expect(editable(tester, 'New password').obscureText, isTrue);
      expect(editable(tester, 'Confirm new password').obscureText, isTrue);
      expect(find.text(passwordPolicy), findsOneWidget);

      await tester.enterText(
        find.widgetWithText(TextFormField, 'New password'),
        'a-long-new-password',
      );
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Confirm new password'),
        'a-long-new-passwordX',
      );
      await tester.tap(find.byTooltip('Show new password'));
      await tester.pumpAndSettle();
      expect(editable(tester, 'New password').obscureText, isFalse);
      expect(editable(tester, 'Confirm new password').obscureText, isTrue);

      await tester.tap(find.text('Update password'));
      await tester.pumpAndSettle();
      expect(find.text('Passwords must match.'), findsOneWidget);
      expect(auth.passwords, isEmpty);

      await tester.enterText(
        find.widgetWithText(TextFormField, 'Confirm new password'),
        'a-long-new-password',
      );
      await tester.tap(find.text('Update password'));
      await tester.pumpAndSettle();
      expect(auth.passwords, ['a-long-new-password']);
    });

    testWidgets('a reopened form is obscured again', (tester) async {
      await pumpScreen(tester, const LoginScreen());
      await tester.tap(find.byTooltip('Show password'));
      await tester.pumpAndSettle();
      await tester.pumpWidget(const SizedBox());
      await pumpScreen(tester, const LoginScreen());
      expect(editable(tester, 'Password').obscureText, isTrue);
    });
  });

  group('BG-48 actionable failures', () {
    Future<void> signInFails(
      WidgetTester tester,
      Object failure,
      String expected,
    ) async {
      await pumpScreen(tester, const LoginScreen(), failure: failure);
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Email'),
        'alice@example.test',
      );
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Password'),
        'secret-password-1',
      );
      await tester.tap(find.text('Sign in'));
      await tester.pumpAndSettle();
      expect(find.text(expected), findsOneWidget);
      // The typed password never reaches any visible message.
      expect(
        find.byWidgetPredicate(
          (w) => w is Text && (w.data ?? '').contains('secret-password-1'),
        ),
        findsNothing,
      );
    }

    testWidgets('400 invalid credentials', (tester) async {
      await signInFails(
        tester,
        const AuthApiException(
          'Invalid login credentials',
          statusCode: '400',
          code: 'invalid_credentials',
        ),
        'Email or password is incorrect.',
      );
    });

    testWidgets('unconfirmed email', (tester) async {
      await signInFails(
        tester,
        const AuthApiException(
          'Email not confirmed',
          statusCode: '400',
          code: 'email_not_confirmed',
        ),
        authFailureMessage(
          const AuthApiException('', code: 'email_not_confirmed'),
          AuthAction.signIn,
        ),
      );
    });

    testWidgets('network failure', (tester) async {
      await signInFails(
        tester,
        AuthRetryableFetchException(message: 'offline'),
        'Could not reach the sign-in service. Check your connection and try again.',
      );
    });

    testWidgets('422 on password update explains the policy', (tester) async {
      await pumpScreen(
        tester,
        const RecoveryScreen(),
        failure: const AuthApiException(
          'provider detail',
          statusCode: '422',
          code: 'same_password',
        ),
      );
      for (final label in ['New password', 'Confirm new password']) {
        await tester.enterText(
          find.widgetWithText(TextFormField, label),
          'a-long-new-password',
        );
      }
      await tester.tap(find.text('Update password'));
      await tester.pumpAndSettle();
      expect(
        find.text('Choose a password different from your current one.'),
        findsOneWidget,
      );
      expect(find.textContaining('provider detail'), findsNothing);
    });

    testWidgets('offline reset request says retry, without the email', (
      tester,
    ) async {
      final auth = await pumpScreen(tester, const LoginScreen());
      auth.resetFailure = const ResetUnreachable();
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Email'),
        'alice@example.test',
      );
      await tester.tap(find.text('Forgot password?'));
      await tester.pumpAndSettle();
      expect(find.text(Authentication.resetUnreachable), findsOneWidget);
    });

    test('mapping covers provider codes and never echoes provider text', () {
      const secret = 'token=abc alice@example.test';
      final cases = <Object, String>{
        const AuthApiException(secret, statusCode: '429'):
            'Too many attempts. Wait a few minutes before trying again.',
        const AuthApiException(secret, code: 'over_email_send_rate_limit'):
            'Too many attempts. Wait a few minutes before trying again.',
        const AuthApiException(
          secret,
          statusCode: '403',
          code: 'session_not_found',
        ): 'Your recovery link has expired or was already used. Go back to sign in and request a new link.',
        const AuthApiException(secret, statusCode: '401'): 'Your recovery link has expired or was already used. Go back to sign in and request a new link.',
        const AuthApiException(secret, statusCode: '422'): 'That password was not accepted. Use at least 12 characters and one you have not used here before.',
        AuthWeakPasswordException(
          message: secret,
          statusCode: '422',
          reasons: const ['pwned'],
        ): 'This password has appeared in a known data breach. Choose a different one.',
        const ApiFailure('Request a new recovery link.'):
            'Request a new recovery link.',
        StateError(secret): 'Could not update your password. Check your connection or request a new recovery link.',
      };
      cases.forEach((error, expected) {
        final message = authFailureMessage(error, AuthAction.updatePassword);
        expect(message, expected, reason: '$error');
        expect(message, isNot(contains('token')));
      });
    });
  });

  test(
    'reset still hides provider rejections but reports no connection',
    () async {
      Future<Object?> outcome(http.Client httpClient) async {
        final client = SupabaseClient(
          'https://example.test',
          'publishable-test',
          authOptions: const AuthClientOptions(
            autoRefreshToken: false,
            authFlowType: AuthFlowType.pkce,
            pkceAsyncStorage: SecurePkceStorage('example.test'),
          ),
          httpClient: httpClient,
        );
        final container = ProviderContainer(
          overrides: [supabaseProvider.overrideWithValue(client)],
        );
        try {
          await container
              .read(authenticationProvider.notifier)
              .requestReset('unknown@example.test');
          return null;
        } catch (error) {
          return error;
        } finally {
          container.dispose();
          await client.dispose();
        }
      }

      for (final status in [400, 422, 429, 500, 503]) {
        expect(
          await outcome(MockClient((_) async => http.Response('{}', status))),
          isNull,
          reason: '$status',
        );
      }
      expect(
        await outcome(
          MockClient((_) async => throw http.ClientException('offline')),
        ),
        isA<ResetUnreachable>(),
      );
    },
  );
}
