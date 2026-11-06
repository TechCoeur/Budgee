import 'dart:io';
import 'dart:ui' as ui;

import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:budgee_app/app.dart';
import 'package:supabase_flutter/supabase_flutter.dart';
import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/core/authentication.dart';
import 'package:budgee_app/core/theme.dart';
import 'package:budgee_app/features/dashboard/money_home.dart';

final plan = <String, dynamic>{
  'asOf': '2026-10-10',
  'horizonEnd': '2026-11-09',
  'safeToSpendMinor': 700000,
  'confirmedAvailableMinor': 3000000,
  'suggestedSavingsMinor': 0,
  'breakdown': {
    'reservedMinor': 0,
    'essentialsMinor': 1200000,
    'debtMinimumsMinor': 800000,
    'otherExpensesMinor': 0,
    'bufferMinor': 200000,
    'plannedSavingsMinor': 100000,
  },
  'shortages': [],
  'timeline': [],
  'assumptions': ['Expected income is projected, never confirmed cash.'],
};
void main() {
  testWidgets(
    'failed forecast shows retry and recovers authoritative amounts',
    (tester) async {
      var attempts = 0;
      var connected = false;
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            forecastProvider.overrideWith((_) async {
              attempts++;
              if (!connected) {
                throw const ApiFailure('Could not connect. Retry your plan.');
              }
              return plan;
            }),
          ],
          child: MaterialApp(theme: budgeeTheme(), home: const MoneyHome()),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('Could not connect. Retry your plan.'), findsOneWidget);
      expect(find.text('₱7,000.00'), findsNothing);
      final failedAttempts = attempts;
      expect(failedAttempts, greaterThan(1));
      connected = true;
      await tester.tap(find.text('Retry'));
      await tester.pumpAndSettle();
      expect(attempts, failedAttempts + 1);
      expect(find.text('Could not connect. Retry your plan.'), findsNothing);
      expect(find.text('₱7,000.00'), findsOneWidget);
      expect(find.text('₱30,000.00'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );
  testWidgets(
    'configured signed-out startup requires login before wallet access',
    (tester) async {
      var walletRequested = false;
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authenticationProvider.overrideWith(SignedOutAuthentication.new),
            walletProvider.overrideWith((_) async {
              walletRequested = true;
              return null;
            }),
          ],
          child: const BudgeeApp(configured: true),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('Sign in'), findsOneWidget);
      expect(find.text('Create an account'), findsOneWidget);
      expect(walletRequested, isFalse);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets('a recovery session cannot load financial data', (tester) async {
    final auth = ControlledAuthentication(
      AuthSnapshot(session: testSession('alice'), recovering: true),
    );
    var loaded = false;
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authenticationProvider.overrideWith(() => auth),
          walletProvider.overrideWith((_) async {
            loaded = true;
            return {};
          }),
        ],
        child: const BudgeeApp(configured: true),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.text('Choose a new password'), findsOneWidget);
    expect(loaded, false);
    await tester.enterText(
      find.widgetWithText(TextFormField, 'New password'),
      'short',
    );
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Confirm new password'),
      'different',
    );
    await tester.tap(find.text('Update password'));
    await tester.pumpAndSettle();
    expect(find.text('Use at least 12 characters.'), findsOneWidget);
    expect(find.text('Passwords must match.'), findsOneWidget);
  });
  testWidgets('reset email can be requested without providing a password', (
    tester,
  ) async {
    final auth = ControlledAuthentication(const AuthSnapshot());
    await tester.pumpWidget(
      ProviderScope(
        overrides: [authenticationProvider.overrideWith(() => auth)],
        child: const BudgeeApp(configured: true),
      ),
    );
    await tester.pumpAndSettle();
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Email'),
      'alice@example.test',
    );
    await tester.tap(find.text('Forgot password?'));
    await tester.pumpAndSettle();
    expect(auth.resetEmail, 'alice@example.test');
    expect(find.text(Authentication.resetNotice), findsOneWidget);
    expect(find.text('Use at least 12 characters.'), findsNothing);
  });
  testWidgets(
    'account switches discard record drafts, navigation and visible user data',
    (tester) async {
      final auth = ControlledAuthentication(
        AuthSnapshot(session: testSession('alice')),
      );
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authenticationProvider.overrideWith(() => auth),
            walletProvider.overrideWith((ref) async {
              ref.watch(authenticationProvider);
              return {};
            }),
            forecastProvider.overrideWith((ref) async {
              final user = ref.watch(authenticationProvider).session?.user.id;
              return {
                ...plan,
                'safeToSpendMinor': user == 'alice' ? 12300 : 45600,
              };
            }),
            recordsProvider.overrideWith((ref, path) async => []),
          ],
          child: const BudgeeApp(configured: true),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('₱123.00'), findsOneWidget);
      await tester.tap(find.text('More'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Income sources'));
      await tester.pumpAndSettle();
      await tester.tap(find.byIcon(Icons.add));
      await tester.pumpAndSettle();
      await tester.enterText(
        find.byType(TextFormField).first,
        'Alice private draft',
      );
      auth.change(AuthSnapshot(session: testSession('bob'), epoch: 1));
      await tester.pumpAndSettle();
      expect(find.text('Alice private draft'), findsNothing);
      expect(find.text('₱123.00'), findsNothing);
      expect(find.text('₱456.00'), findsOneWidget);
      expect(find.text('My money plan'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );
  testWidgets('unconfigured startup provides a safe branded state', (
    tester,
  ) async {
    await tester.pumpWidget(
      const ProviderScope(child: BudgeeApp(configured: false)),
    );
    await tester.pumpAndSettle();
    expect(find.text('Make room for what matters.'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });
  testWidgets(
    'dashboard separates confirmed cash, spendable cash and expected income',
    (tester) async {
      final previewPath = Platform.environment['BUDGEE_PREVIEW_PATH'];
      if (previewPath != null) {
        final loader = FontLoader('Nunito')
          ..addFont(rootBundle.load('assets/fonts/Nunito.ttf'));
        await tester.runAsync(loader.load);
        final icons = FontLoader('MaterialIcons')
          ..addFont(rootBundle.load('fonts/MaterialIcons-Regular.otf'));
        await tester.runAsync(icons.load);
      }
      final boundaryKey = GlobalKey();

      tester.view.physicalSize = const Size(390, 844);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      await tester.pumpWidget(
        ProviderScope(
          overrides: [forecastProvider.overrideWith((_) async => plan)],
          child: RepaintBoundary(
            key: boundaryKey,
            child: MaterialApp(
              debugShowCheckedModeBanner: false,
              theme: budgeeTheme(),
              home: const MoneyHome(),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('₱7,000.00'), findsOneWidget);
      expect(find.text('₱30,000.00'), findsOneWidget);
      expect(find.text('Confirmed available money'), findsOneWidget);
      expect(tester.takeException(), isNull);
      if (previewPath != null) {
        final boundary =
            boundaryKey.currentContext!.findRenderObject()
                as RenderRepaintBoundary;
        await tester.runAsync(() async {
          final image = await boundary.toImage(pixelRatio: 2);
          final bytes = await image.toByteData(format: ui.ImageByteFormat.png);
          final file = File(previewPath);
          await file.parent.create(recursive: true);
          await file.writeAsBytes(bytes!.buffer.asUint8List());
          image.dispose();
        });
      }
    },
  );
  testWidgets('shortage remains visible and extra savings are zero', (
    tester,
  ) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          forecastProvider.overrideWith(
            (_) async => {
              ...plan,
              'shortages': [
                {'on': '2026-10-15', 'amountMinor': 10000},
              ],
            },
          ),
        ],
        child: MaterialApp(theme: budgeeTheme(), home: const MoneyHome()),
      ),
    );
    await tester.pumpAndSettle();
    await tester.scrollUntilVisible(
      find.text('Your plan has a projected shortage'),
      100,
    );
    expect(find.text('Your plan has a projected shortage'), findsOneWidget);
    await tester.tap(find.text('Goals'));
    await tester.pumpAndSettle();
    expect(find.text('₱0.00'), findsOneWidget);
  });
}

class SignedOutAuthentication extends Authentication {
  @override
  AuthSnapshot build() => const AuthSnapshot();
}

Session testSession(String id) => Session(
  accessToken: 'test-token',
  tokenType: 'bearer',
  user: User(
    id: id,
    appMetadata: const {},
    userMetadata: const {},
    aud: 'authenticated',
    createdAt: '2026-01-01',
  ),
);

class ControlledAuthentication extends Authentication {
  ControlledAuthentication(this.initial);
  final AuthSnapshot initial;
  String? resetEmail;
  @override
  AuthSnapshot build() => initial;
  void change(AuthSnapshot snapshot) {
    state = snapshot;
  }

  @override
  Future<void> requestReset(String email) async {
    resetEmail = email;
  }
}
