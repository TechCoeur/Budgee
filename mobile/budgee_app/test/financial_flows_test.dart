import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/dates.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/features/payments/obligation_actions.dart';
import 'package:budgee_app/features/payments/payment_history_screen.dart';
import 'package:budgee_app/features/records/record_form.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class RecordingApi extends ApiClient {
  RecordingApi() : super('https://example.test', () async => 'test');
  String? lastPath;
  Map<String, dynamic>? lastBody;
  String? lastMethod;
  final responses = <String, dynamic>{};

  @override
  Future<dynamic> get(String path) async {
    if (path.contains('/page?')) {
      final base = path.split('/page?').first;
      return {
        'items': responses[base] ?? <Map<String, dynamic>>[],
        'nextCursor': null,
      };
    }
    return responses[path] ?? <Map<String, dynamic>>[];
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

void main() {
  testWidgets('variable expense form sends classification and estimate', (
    tester,
  ) async {
    final api = RecordingApi();
    await tester.pumpWidget(
      ProviderScope(
        overrides: [apiProvider.overrideWith((ref) => api)],
        child: const MaterialApp(home: RecordForm('expense')),
      ),
    );
    await tester.enterText(find.widgetWithText(TextFormField, 'Name'), 'Power');
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Amount (PHP)'),
      '20.00',
    );
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Category'),
      'Utilities',
    );
    await tester.tap(find.text('Variable estimate'));
    await tester.ensureVisible(find.text('Save'));
    await tester.tap(find.text('Save'));
    await tester.pump();
    expect(api.lastPath, '/expenses');
    expect(api.lastBody?['amountMinor'], 2000);
    expect(api.lastBody?['category'], 'Utilities');
    expect(api.lastBody?['isVariable'], true);
  });

  testWidgets('debt payment sends explicit principal allocation', (
    tester,
  ) async {
    final api = RecordingApi();
    api.responses['/debts/22222222-2222-2222-2222-222222222222/extra-payment-guidance'] =
        {'suggestedExtraRepaymentMinor': 0, 'horizonEnd': '2027-02-13'};
    await tester.pumpWidget(
      ProviderScope(
        overrides: [apiProvider.overrideWith((ref) => api)],
        child: MaterialApp(
          home: ObligationActions({
            'id': '11111111-1111-1111-1111-111111111111',
            'debtId': '22222222-2222-2222-2222-222222222222',
            'name': 'Loan',
            'on': '2026-11-20',
            'kind': 'DebtMinimum',
            'amountMinor': -1000,
            'reservedMinor': 0,
          }),
        ),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.textContaining('No extra repayment suggested'), findsOneWidget);
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Principal paid (PHP)'),
      '8.00',
    );
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Interest paid (PHP)'),
      '2.00',
    );
    await tester.ensureVisible(find.text('Record payment made'));
    await tester.tap(find.text('Record payment made'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Record payment').last);
    await tester.pumpAndSettle();
    expect(
      api.lastPath,
      '/obligations/11111111-1111-1111-1111-111111111111/pay',
    );
    expect(api.lastBody?['amountMinor'], 1000);
    expect(api.lastBody?['principalMinor'], 800);
    expect(api.lastBody?['interestMinor'], 200);
  });

  testWidgets('completed payment remains reachable for correction', (
    tester,
  ) async {
    final api = RecordingApi();
    const obligationId = '11111111-1111-1111-1111-111111111111';
    api.responses['/payments'] = [
      {
        'id': '33333333-3333-3333-3333-333333333333',
        'obligationId': obligationId,
        'amountMinor': 1000,
        'actualOn': '2026-11-15',
        'confirmedAt': '2026-11-15T01:00:00Z',
        'principalMinor': null,
      },
    ];
    api.responses['/obligations'] = [
      {
        'id': obligationId,
        'name': 'Power',
        'dueOn': '2026-11-15',
        'kind': 'EssentialExpense',
        'debtId': null,
        'reservedMinor': 0,
      },
    ];
    await tester.pumpWidget(
      ProviderScope(
        overrides: [apiProvider.overrideWith((ref) => api)],
        child: const MaterialApp(home: PaymentHistoryScreen()),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.text('Power'), findsOneWidget);
    await tester.tap(find.text('Power'));
    await tester.pumpAndSettle();
    expect(find.text('Correct'), findsOneWidget);
    expect(find.text('Record payment made'), findsNothing);
  });

  testWidgets('payment history lists card purchases with card names', (
    tester,
  ) async {
    final api = RecordingApi();
    api.responses['/cards'] = [
      {
        'card': {'id': 'card-1', 'name': 'Visa'},
      },
    ];
    api.responses['/card-entries'] = [
      {
        'id': 'entry-1',
        'cardId': 'card-1',
        'kind': 'Purchase',
        'merchant': 'Phone shop',
        'amountMinor': 1200000,
        'actualOn': '2026-12-04',
        'paymentPlan': 'Installments',
        'installmentMonths': 12,
      },
    ];
    await tester.pumpWidget(
      ProviderScope(
        overrides: [apiProvider.overrideWith((ref) => api)],
        child: const MaterialApp(home: PaymentHistoryScreen()),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.text('Card spending'), findsOneWidget);
    expect(find.text('Purchase · Phone shop'), findsOneWidget);
    expect(
      find.text('Visa · ${formatDay('2026-12-04')} · 12 months'),
      findsOneWidget,
    );
  });
}
