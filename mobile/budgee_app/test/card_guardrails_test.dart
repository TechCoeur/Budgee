import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/dates.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/features/cards/cards_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class CardApi extends ApiClient {
  CardApi() : super('https://example.test', () async => 'test');
  Map<String, dynamic>? lastBody;
  String? lastPath;
  String? lastMethod;
  List<dynamic> cards = [];

  @override
  Future<dynamic> get(String path) async {
    if (path == '/cards') return cards;
    if (path.startsWith('/debts/page')) {
      return {'items': <dynamic>[], 'nextCursor': null};
    }
    return <dynamic>[];
  }

  @override
  Future<dynamic> write(
    String path,
    Map<String, dynamic> body, {
    String method = 'POST',
  }) async {
    lastPath = path;
    lastBody = body;
    lastMethod = method;
    return {'id': '00000000-0000-0000-0000-000000000001'};
  }
}

Map<String, dynamic> cardSummary(
  String name,
  String warning, {
  bool enabled = true,
}) => {
  'card': {
    'id': '00000000-0000-0000-0000-000000000001',
    'name': name,
    'institution': 'Sample bank',
    'lastFour': '1234',
    'kind': 'Debit',
    'debtId': null,
    'period': 'Monthly',
    'cutoffDay': null,
    'dueDay': null,
    'capMinor': 1000000,
    'warningPercent': 80,
    'alertsEnabled': enabled,
    'updatedAt': '2026-12-04T04:00:00Z',
  },
  'periodStart': '2026-12-01',
  'periodEnd': '2026-12-31',
  'spentMinor': warning == 'limit' ? 1000000 : 800000,
  'remainingMinor': warning == 'limit' ? 0 : 200000,
  'recordedCashMinor': 1500000,
  'safeToSpendMinor': 500000,
  'warning': warning,
};

void main() {
  testWidgets(
    'record activity exposes purchase details and optional installment interest',
    (tester) async {
      final api = CardApi();
      final credit = cardSummary('Credit', 'ok');
      (credit['card'] as Map<String, dynamic>)['kind'] = 'Credit';
      (credit['card'] as Map<String, dynamic>)['dueDay'] = 5;
      credit['outstandingMinor'] = 0;
      credit['availableCreditMinor'] = 1000000;
      credit['nextPaymentDueOn'] = '2026-12-05';
      api.cards = [credit];
      await tester.pumpWidget(
        ProviderScope(
          overrides: [apiProvider.overrideWith((ref) => api)],
          child: const MaterialApp(home: CardsScreen()),
        ),
      );
      await tester.pumpAndSettle();
      await tester.tap(find.text('Record activity'));
      await tester.pumpAndSettle();
      expect(find.text('Item or receipt number (optional)'), findsOneWidget);
      expect(find.text('Payment terms'), findsOneWidget);
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Amount'),
        '120.00',
      );
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Item or receipt number (optional)'),
        'Receipt 42',
      );
      await tester.ensureVisible(find.text('One-time payment'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('One-time payment'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Installments').last);
      await tester.pumpAndSettle();
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Number of months'),
        '6',
      );
      await tester.ensureVisible(find.text('Record activity').last);
      await tester.tap(find.text('Record activity').last);
      await tester.pumpAndSettle();
      expect(api.lastBody?['itemReference'], 'Receipt 42');
      expect(api.lastBody?['paymentPlan'], 'Installments');
      expect(api.lastBody?['installmentMonths'], 6);
      expect(api.lastBody?['expectedInterestMinor'], null);
      expect(api.lastBody?['expectedInterestRateBps'], null);
    },
  );

  testWidgets(
    'existing balance on a credit card schedules a payoff without purchase details',
    (tester) async {
      final api = CardApi();
      final credit = cardSummary('Credit', 'ok');
      (credit['card'] as Map<String, dynamic>)['kind'] = 'Credit';
      (credit['card'] as Map<String, dynamic>)['dueDay'] = 5;
      credit['outstandingMinor'] = 0;
      credit['availableCreditMinor'] = 1000000;
      credit['nextPaymentDueOn'] = '2026-12-05';
      api.cards = [credit];
      await tester.pumpWidget(
        ProviderScope(
          overrides: [apiProvider.overrideWith((ref) => api)],
          child: const MaterialApp(home: CardsScreen()),
        ),
      );
      await tester.pumpAndSettle();
      await tester.tap(find.text('Record activity'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Purchase').last);
      await tester.pumpAndSettle();
      await tester.tap(find.text('Existing balance').last);
      await tester.pumpAndSettle();
      expect(find.text('Balance as of'), findsOneWidget);
      expect(find.text('Merchant (optional)'), findsNothing);
      expect(find.text('Item or receipt number (optional)'), findsNothing);
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Amount'),
        '45000.00',
      );
      await tester.ensureVisible(find.text('Pay in full on next due date'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Pay in full on next due date'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Pay off over several months').last);
      await tester.pumpAndSettle();
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Number of months'),
        '12',
      );
      await tester.ensureVisible(find.text('Record activity').last);
      await tester.tap(find.text('Record activity').last);
      await tester.pumpAndSettle();
      expect(api.lastBody?['kind'], 'ExistingBalance');
      expect(api.lastBody?['amountMinor'], 4500000);
      expect(api.lastBody?['paymentPlan'], 'Installments');
      expect(api.lastBody?['installmentMonths'], 12);
      expect(api.lastBody?['merchant'], null);
      expect(api.lastBody?['approvalSlip'], null);
    },
  );

  testWidgets(
    'narrow PWA shows manual-data warning, per-card cap and safe-to-spend',
    (tester) async {
      tester.view.physicalSize = const Size(360, 760);
      tester.view.devicePixelRatio = 1;
      addTearDown(() {
        tester.view.resetPhysicalSize();
        tester.view.resetDevicePixelRatio();
      });
      final api = CardApi()..cards = [cardSummary('Daily debit', 'near')];
      await tester.pumpWidget(
        ProviderScope(
          overrides: [apiProvider.overrideWith((ref) => api)],
          child: const MaterialApp(home: CardsScreen()),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.textContaining('Manually'), findsNothing);
      expect(find.textContaining('may differ from your bank'), findsOneWidget);
      expect(find.text('Daily debit'), findsOneWidget);
      expect(
        find.text('Approaching your personal spending cap'),
        findsOneWidget,
      );
      expect(find.text('Safe to spend'), findsOneWidget);
      expect(find.text('₱5,000.00'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets('cap reached remains visible when early warnings are disabled', (
    tester,
  ) async {
    final api = CardApi()
      ..cards = [cardSummary('Debit', 'limit', enabled: false)];
    await tester.pumpWidget(
      ProviderScope(
        overrides: [apiProvider.overrideWith((ref) => api)],
        child: const MaterialApp(home: CardsScreen()),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.text('Personal spending cap reached'), findsOneWidget);
    expect(find.textContaining('₱0.00 left'), findsOneWidget);
  });

  testWidgets(
    'credit card separates cycle, outstanding and estimated available credit',
    (tester) async {
      final api = CardApi();
      final credit = cardSummary('Credit', 'near');
      (credit['card'] as Map<String, dynamic>)['kind'] = 'Credit';
      (credit['card'] as Map<String, dynamic>)['dueDay'] = 5;
      credit['outstandingMinor'] = 550000;
      credit['availableCreditMinor'] = 450000;
      credit['nextPaymentDueOn'] = '2026-12-05';
      api.cards = [credit];
      await tester.pumpWidget(
        ProviderScope(
          overrides: [apiProvider.overrideWith((ref) => api)],
          child: const MaterialApp(home: CardsScreen()),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('Outstanding'), findsOneWidget);
      expect(find.text('₱5,500.00'), findsOneWidget);
      expect(find.text('Estimated available credit'), findsOneWidget);
      expect(find.text('₱4,500.00'), findsOneWidget);
      expect(find.text('Next cutoff'), findsOneWidget);
      expect(find.text(formatDay('2026-12-31')), findsOneWidget);
      expect(find.text('Next recorded payment'), findsOneWidget);
      expect(find.text(formatDay('2026-12-05')), findsOneWidget);
    },
  );

  testWidgets(
    'card form sends manual debit settings without card credentials',
    (tester) async {
      final api = CardApi();
      await tester.pumpWidget(
        ProviderScope(
          overrides: [apiProvider.overrideWith((ref) => api)],
          child: const MaterialApp(home: CardsScreen()),
        ),
      );
      await tester.pumpAndSettle();
      await tester.tap(find.text('Add card'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Credit card').last);
      await tester.pumpAndSettle();
      await tester.tap(find.text('Debit card').last);
      await tester.pumpAndSettle();
      await tester.enterText(
        find.widgetWithText(TextField, 'Card nickname'),
        'Daily',
      );
      await tester.enterText(
        find.widgetWithText(TextField, 'Bank or institution'),
        'Sample bank',
      );
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Personal spending cap'),
        '1000.00',
      );
      await tester.ensureVisible(find.text('Save card'));
      await tester.tap(find.text('Save card'));
      await tester.pumpAndSettle();
      expect(api.lastPath, '/cards');
      expect(api.lastBody?['kind'], 'Debit');
      expect(api.lastBody?['period'], 'Monthly');
      expect(api.lastBody?['capMinor'], 100000);
      expect(api.lastBody?['lastFour'], null);
    },
  );

  testWidgets('credit card creates a debt without a prior debt setup', (
    tester,
  ) async {
    final api = CardApi();
    await tester.pumpWidget(
      ProviderScope(
        overrides: [apiProvider.overrideWith((ref) => api)],
        child: const MaterialApp(home: CardsScreen()),
      ),
    );
    await tester.pumpAndSettle();
    await tester.tap(find.text('Add card'));
    await tester.pumpAndSettle();
    expect(
      find.textContaining('also creates its Credit Card debt'),
      findsOneWidget,
    );
    expect(
      tester
          .widget<FilledButton>(find.widgetWithText(FilledButton, 'Save card'))
          .onPressed,
      isNotNull,
    );
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Card nickname'),
      'Main card',
    );
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Bank or institution'),
      'Sample bank',
    );
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Personal spending cap'),
      '1000',
    );
    await tester.ensureVisible(find.text('Save card'));
    await tester.tap(find.text('Save card'));
    await tester.pumpAndSettle();
    expect(api.lastPath, '/cards');
    expect(api.lastBody?['kind'], 'Credit');
    expect(api.lastBody?['debtId'], null);
  });
}
