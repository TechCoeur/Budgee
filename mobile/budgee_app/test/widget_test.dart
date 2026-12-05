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
import 'package:budgee_app/core/branding.dart';
import 'package:budgee_app/features/dashboard/money_home.dart';
import 'package:budgee_app/features/onboarding/wallet_settings_screen.dart';
import 'package:budgee_app/features/records/records_screen.dart';
import 'package:budgee_app/features/privacy/privacy_screen.dart';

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
    'failed refresh hides stale cash and dates the unavailable plan',
    (tester) async {
      var connected = true;
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            forecastProvider.overrideWith((_) async {
              if (!connected) throw const ApiFailure('Could not connect.');
              return {...plan, 'calculatedAt': '2026-10-10T01:00:00Z'};
            }),
          ],
          child: MaterialApp(theme: budgeeTheme(), home: const MoneyHome()),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('₱7,000.00'), findsOneWidget);
      connected = false;
      await tester.tap(find.byTooltip('Refresh money plan'));
      await tester.pumpAndSettle();
      expect(
        find.textContaining('Plan unavailable. Last calculated 10 Oct'),
        findsOneWidget,
      );
      expect(find.text('₱7,000.00'), findsNothing);
      expect(find.text('Could not connect.'), findsOneWidget);
    },
  );
  testWidgets('Plan labels confirmed, expected and shortfall funding', (
    tester,
  ) async {
    final fundedPlan = <String, dynamic>{
      ...plan,
      'calculatedAt': '2026-10-10T01:00:00Z',
      'timeline': [
        {
          'id': '11111111-1111-1111-1111-111111111111',
          'name': 'Rent',
          'on': '2026-10-11',
          'kind': 'EssentialExpense',
          'projectedBalanceMinor': 200000,
          'amountMinor': -300000,
        },
      ],
      'funding': [
        {
          'obligationId': '11111111-1111-1111-1111-111111111111',
          'confirmedMinor': 100000,
          'reservedMinor': 50000,
          'expectedIncome': [
            {
              'incomeId': '22222222-2222-2222-2222-222222222222',
              'amountMinor': 100000,
            },
          ],
          'shortfallMinor': 50000,
        },
      ],
    };
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          forecastProvider.overrideWith((_) async => fundedPlan),
          paydayPlanProvider.overrideWith(
            (_) async => {
              'confirmedAvailableMinor': 0,
              'paydays': <String>[],
              'intervals': <dynamic>[],
            },
          ),
        ],
        child: MaterialApp(theme: budgeeTheme(), home: const MoneyHome()),
      ),
    );
    await tester.pumpAndSettle();
    await tester.tap(find.text('Plan'));
    await tester.pumpAndSettle();
    expect(find.textContaining('Calculated 10 Oct'), findsOneWidget);
    expect(find.text('By payday'), findsOneWidget);
    await tester.scrollUntilVisible(
      find.textContaining('Confirmed: ₱1,000.00'),
      200,
      scrollable: find.byType(Scrollable).first,
    );
    expect(find.textContaining('Confirmed: ₱1,000.00'), findsOneWidget);
    expect(find.textContaining('Expected payday: ₱1,000.00'), findsOneWidget);
    expect(find.textContaining('Shortfall: ₱500.00'), findsOneWidget);
  });
  testWidgets('first plan guide opens the Finance entry points', (
    tester,
  ) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          forecastProvider.overrideWith((_) async => plan),
          recordsProvider.overrideWith((ref, path) async => []),
        ],
        child: MaterialApp(theme: budgeeTheme(), home: const MoneyHome()),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.text('Build your first money plan'), findsOneWidget);
    await tester.ensureVisible(find.text('Add financial details'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Add financial details'));
    await tester.pumpAndSettle();
    expect(find.text('Financial data'), findsOneWidget);
    expect(find.text('Income sources'), findsOneWidget);
    expect(find.text('Debts & loans'), findsOneWidget);
    expect(find.text('Expenses'), findsOneWidget);
    await tester.scrollUntilVisible(
      find.text('Milestones'),
      200,
      scrollable: find.byType(Scrollable).last,
    );
    await tester.scrollUntilVisible(
      find.text('Income sources'),
      -200,
      scrollable: find.byType(Scrollable).last,
    );
    await tester.tap(find.text('More'));
    await tester.pumpAndSettle();
    expect(find.text('Milestones'), findsNothing);
    await tester.tap(find.text('Finance'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Income sources'));
    await tester.pumpAndSettle();
    expect(find.text('Income'), findsOneWidget);
  });
  testWidgets(
    'income screen opens source management with future schedule status',
    (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            recordsProvider.overrideWith((ref, path) async => []),
            incomeSourcesProvider.overrideWith(
              (_) async => [
                {
                  'id': 'source-1',
                  'name': 'Salary',
                  'amountMinor': 500000,
                  'anchorOn': '2026-01-31',
                  'frequency': 'Monthly',
                  'active': true,
                },
              ],
            ),
          ],
          child: MaterialApp(
            theme: budgeeTheme(),
            home: const RecordsScreen('income'),
          ),
        ),
      );
      await tester.pumpAndSettle();
      await tester.tap(find.byTooltip('Manage income sources'));
      await tester.pumpAndSettle();
      expect(find.text('Income sources'), findsOneWidget);
      expect(find.text('Salary'), findsOneWidget);
      expect(find.textContaining('Monthly'), findsOneWidget);
      expect(find.byType(PopupMenuButton<String>), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );
  testWidgets(
    'wallet settings disclose supported locale and correction reason',
    (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            walletProvider.overrideWith(
              (_) async => {
                'availableMinor': 10000,
                'bufferMinor': 2000,
                'plannedSavingsMinor': 1000,
                'currency': 'PHP',
                'timezone': 'Asia/Manila',
              },
            ),
          ],
          child: MaterialApp(
            theme: budgeeTheme(),
            home: const WalletSettingsScreen(),
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(
        find.textContaining('currently supports PHP and Asia/Manila'),
        findsOneWidget,
      );
      expect(find.text('Confirmed available cash'), findsOneWidget);
      expect(find.text('₱100.00'), findsOneWidget);
      await tester.scrollUntilVisible(
        find.text('Save cash correction'),
        100,
        scrollable: find.byType(Scrollable).first,
      );
      expect(find.text('Reason for correction'), findsOneWidget);
      expect(find.text('Save preferences'), findsOneWidget);
      expect(find.text('Save cash correction'), findsOneWidget);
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
  testWidgets('onboarding sign-out discards the opening-balance draft', (
    tester,
  ) async {
    final auth = ControlledAuthentication(
      AuthSnapshot(session: testSession('alice')),
    );
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authenticationProvider.overrideWith(() => auth),
          securityStatusProvider.overrideWith((_) async => {'verified': true}),
          deletionStatusProvider.overrideWith((_) async => 'active'),
          privacyConsentProvider.overrideWith(
            (_) async => {'noticeVersion': privacyNoticeVersion},
          ),
          walletProvider.overrideWith((_) async => null),
        ],
        child: const BudgeeApp(configured: true),
      ),
    );
    await tester.pumpAndSettle();
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Confirmed available money'),
      '123.45',
    );
    await tester.tap(find.byTooltip('Sign out'));
    await tester.pumpAndSettle();
    expect(auth.signOutCalls, 1);
    expect(find.text('Sign in'), findsOneWidget);
    expect(find.text('123.45'), findsNothing);
    auth.change(AuthSnapshot(session: testSession('bob'), epoch: 2));
    await tester.pumpAndSettle();
    expect(find.text('Your starting point'), findsOneWidget);
    expect(find.text('123.45'), findsNothing);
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
  testWidgets('a recovery-link error replaces an earlier delivery notice', (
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
    expect(find.text(Authentication.resetNotice), findsOneWidget);
    const notice = 'Could not verify your recovery link. Request a new link.';
    auth.change(const AuthSnapshot(epoch: 1, notice: notice));
    await tester.pumpAndSettle();
    expect(find.text(Authentication.resetNotice), findsNothing);
    expect(find.text(notice), findsOneWidget);
    expect(find.text('Choose a new password'), findsNothing);
    expect(find.text('My money plan'), findsNothing);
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
            securityStatusProvider.overrideWith(
              (_) async => {'verified': true},
            ),
            deletionStatusProvider.overrideWith((_) async => 'active'),
            privacyConsentProvider.overrideWith(
              (_) async => {'noticeVersion': privacyNoticeVersion},
            ),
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
      await tester.tap(find.text('Finance'));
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

  testWidgets(
    'sign-in accepts an existing password shorter than the new-password policy',
    (tester) async {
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
        'test@example.test',
      );
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Password'),
        'old-test-1',
      );
      await tester.tap(find.text('Sign in'));
      await tester.pumpAndSettle();
      expect(auth.signInCalls, 1);
      expect(find.text('Use at least 12 characters.'), findsNothing);
    },
  );
  testWidgets('registration keeps the new-password minimum', (tester) async {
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
      'test@example.test',
    );
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Password'),
      'old-test-1',
    );
    await tester.tap(find.text('Create an account'));
    await tester.pumpAndSettle();
    expect(auth.registerCalls, 0);
    expect(
      find.text('Use at least 12 characters for a new password.'),
      findsOneWidget,
    );
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Password'),
      'new-test-password',
    );
    await tester.tap(find.text('Create an account'));
    await tester.pumpAndSettle();
    expect(auth.registerCalls, 1);
  });
  testWidgets('unconfigured startup provides a safe branded state', (
    tester,
  ) async {
    await tester.pumpWidget(
      const ProviderScope(child: BudgeeApp(configured: false)),
    );
    await tester.pumpAndSettle();
    expect(find.text(budgeeTagline), findsOneWidget);
    expect(tester.takeException(), isNull);
  });
  testWidgets(
    'dashboard separates confirmed cash, spendable cash and expected income',
    (tester) async {
      final previewPath = Platform.environment['BUDGEE_PREVIEW_PATH'];
      if (previewPath != null) {
        for (final entry in {
          'Inter': 'assets/fonts/inter/Inter.ttf',
          'Poppins': 'assets/fonts/poppins/Poppins-Bold.ttf',
        }.entries) {
          final loader = FontLoader(entry.key)
            ..addFont(rootBundle.load(entry.value));
          await tester.runAsync(loader.load);
        }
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
          goalsProvider.overrideWith((_) async => []),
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
  testWidgets(
    'large text keeps shortage, obligation and payment action usable',
    (tester) async {
      tester.view.physicalSize = const Size(390, 844);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final due = <String, dynamic>{
        'id': 'obligation-1',
        'name': 'Electricity',
        'kind': 'Expense',
        'on': '2026-10-15',
        'amountMinor': 120000,
        'projectedBalanceMinor': -10000,
      };
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            forecastProvider.overrideWith(
              (_) async => {
                ...plan,
                'timeline': [due],
                'shortages': [
                  {
                    'on': '2026-10-15',
                    'obligationId': 'obligation-1',
                    'amountMinor': 10000,
                  },
                ],
              },
            ),
          ],
          child: MaterialApp(
            theme: budgeeTheme(),
            builder: (context, child) => MediaQuery(
              data: MediaQuery.of(context)
                  .copyWith(textScaler: const TextScaler.linear(2)),
              child: child!,
            ),
            home: const MoneyHome(),
          ),
        ),
      );
      await tester.pumpAndSettle();
      await tester.scrollUntilVisible(
        find.textContaining('Electricity is'),
        100,
      );
      expect(
        find.textContaining('Electricity is ₱100.00 short'),
        findsOneWidget,
      );
      await tester.scrollUntilVisible(find.text('Electricity'), 100);
      expect(find.textContaining('Amount: ₱1,200.00'), findsOneWidget);
      final action = tester.widget<ListTile>(
        find.ancestor(
          of: find.text('Electricity'),
          matching: find.byType(ListTile),
        ),
      );
      expect(action.onTap, isNotNull);
      expect(tester.takeException(), isNull);
    },
  );
  testWidgets('recorded goal progress is distinct from guidance', (
    tester,
  ) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          forecastProvider.overrideWith(
            (_) async => {...plan, 'suggestedSavingsMinor': 50000},
          ),
          goalsProvider.overrideWith(
            (_) async => [
              {
                'id': 'goal-id',
                'name': 'Emergency fund',
                'targetMinor': 500000,
                'savedMinor': 150000,
                'plannedMinor': 30000,
                'targetOn': null,
                'status': 'Active',
              },
            ],
          ),
        ],
        child: MaterialApp(theme: budgeeTheme(), home: const MoneyHome()),
      ),
    );
    await tester.pumpAndSettle();
    await tester.tap(find.text('Goals'));
    await tester.pumpAndSettle();
    expect(find.text('₱500.00'), findsOneWidget);
    await tester.scrollUntilVisible(find.text('Emergency fund'), 100);
    expect(
      find.textContaining('₱1,500.00 of ₱5,000.00 recorded'),
      findsOneWidget,
    );
    expect(tester.takeException(), isNull);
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
  int signInCalls = 0, registerCalls = 0, signOutCalls = 0;
  @override
  Future<void> signOut({String? notice}) async {
    signOutCalls++;
    state = AuthSnapshot(epoch: state.epoch + 1, notice: notice);
  }

  @override
  Future<void> signIn(String email, String password) async {
    signInCalls++;
  }

  @override
  Future<void> register(String email, String password) async {
    registerCalls++;
  }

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
