import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/features/debts/debt_detail_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

const debt = {
  'id': 'd1',
  'name': 'Car loan',
  'balanceMinor': 920000,
  'minimumMinor': 50000,
};

class DebtApi extends ApiClient {
  DebtApi() : super('https://example.test', () async => 'test');
  final writes = <(String, Map<String, dynamic>)>[];

  @override
  Future<dynamic> get(String path) async {
    if (path == '/debts/d1/payments') {
      return {
        'debtId': 'd1',
        'name': 'Car loan',
        'verifiedPrincipalMinor': 920000,
        'payments': [
          {
            'id': 'p1',
            'actualOn': '2026-12-04',
            'amountMinor': 100000,
            'principalMinor': 80000,
            'interestMinor': 20000,
            'feesMinor': 0,
            'allocationUnknown': false,
            'principalImpact': 'known',
            'reference': 'OR-12345',
            'hasReceipt': true,
            'obligationKind': 'DebtAdditional',
            'obligationDueOn': '2026-12-04',
            'corrections': [],
            'netAmountMinor': 100000,
            'status': 'confirmed',
          },
          {
            'id': 'p2',
            'actualOn': '2026-12-01',
            'amountMinor': 30000,
            'principalMinor': null,
            'interestMinor': null,
            'feesMinor': null,
            'allocationUnknown': true,
            'principalImpact': 'unknown',
            'reference': null,
            'hasReceipt': false,
            'obligationKind': 'DebtMinimum',
            'obligationDueOn': '2026-12-05',
            'corrections': [
              {'kind': 'Reversal', 'amountMinor': 30000},
            ],
            'netAmountMinor': 0,
            'status': 'reversed',
          },
        ],
      };
    }
    if (path.startsWith('/debts/d1/report')) {
      return {
        'from': '2026-12-01',
        'to': '2026-12-04',
        'totalPaidMinor': 130000,
        'netKnownPrincipalReductionMinor': 80000,
        'interestMinor': 20000,
        'feesMinor': 0,
        'unknownAllocationMinor': 30000,
        'correctionsMinor': 30000,
        'balanceAdjustmentMinor': 0,
        'dueMinor': 50000,
        'paidTowardDueMinor': 0,
        'remainingVerifiedPrincipalMinor': 920000,
        'uncertainties': [
          'PHP 300.00 was paid with an unknown principal and interest split.',
        ],
        'events': [],
      };
    }
    if (path.startsWith('/obligations/page')) {
      return {
        'items': [
          {
            'id': 'o1',
            'debtId': 'd1',
            'kind': 'DebtMinimum',
            'dueOn': '2026-12-05',
            'amountMinor': 50000,
            'paidMinor': 0,
            'isCancelled': false,
          },
        ],
        'nextCursor': null,
      };
    }
    throw ApiFailure('Unexpected $path');
  }

  @override
  Future<dynamic> write(
    String path,
    Map<String, dynamic> body, {
    String method = 'POST',
  }) async {
    writes.add((path, body));
    return {'id': 'p3'};
  }
}

Future<DebtApi> pump(WidgetTester tester, Widget home) async {
  final api = DebtApi();
  tester.view.physicalSize = const Size(900, 2400);
  tester.view.devicePixelRatio = 1;
  addTearDown(tester.view.reset);
  await tester.pumpWidget(
    ProviderScope(
      overrides: [apiProvider.overrideWith((ref) => api)],
      child: MaterialApp(home: home),
    ),
  );
  await tester.pumpAndSettle();
  return api;
}

void main() {
  testWidgets('debt detail shows evidence, unknown splits and report labels', (
    tester,
  ) async {
    await pump(tester, const DebtDetailScreen(debt));
    expect(find.text('Verified principal balance'), findsOneWidget);
    expect(find.textContaining('Ref OR-12345'), findsOneWidget);
    expect(
      find.textContaining('Split unknown · principal not reduced'),
      findsOneWidget,
    );
    expect(find.textContaining('Reversed'), findsWidgets);
    expect(
      find.textContaining('unknown principal and interest split'),
      findsOneWidget,
    );
    expect(find.text('Known principal reduction'), findsOneWidget);
    expect(find.text('Record payment'), findsOneWidget);
  });

  testWidgets('recording a payment requires a matching split', (tester) async {
    final api = await pump(tester, const RecordDebtPaymentScreen(debt));
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Amount paid (PHP)'),
      '1000',
    );
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Principal (PHP)'),
      '700',
    );
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Interest (PHP, optional)'),
      '200',
    );
    await tester.tap(find.text('Confirm payment'));
    await tester.pumpAndSettle();
    expect(find.textContaining('must add up'), findsOneWidget);
    expect(api.writes, isEmpty);

    await tester.enterText(
      find.widgetWithText(TextFormField, 'Principal (PHP)'),
      '800',
    );
    await tester.enterText(
      find.widgetWithText(
        TextFormField,
        'Reference or transaction number (optional)',
      ),
      'OR-1',
    );
    await tester.tap(find.text('Confirm payment'));
    await tester.pumpAndSettle();
    final (path, body) = api.writes.single;
    expect(path, '/debts/d1/payments');
    expect(body['amountMinor'], 100000);
    expect(body['principalMinor'], 80000);
    expect(body['interestMinor'], 20000);
    expect(body['allocationUnknown'], false);
    expect(body['reference'], 'OR-1');
    expect(body['obligationId'], isNull);
  });

  testWidgets('unknown split and a scheduled due date are sent as chosen', (
    tester,
  ) async {
    final api = await pump(tester, const RecordDebtPaymentScreen(debt));
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Amount paid (PHP)'),
      '500',
    );
    await tester.tap(find.text('I know the principal and interest split'));
    await tester.pumpAndSettle();
    expect(find.widgetWithText(TextFormField, 'Principal (PHP)'), findsNothing);
    await tester.tap(find.text('Additional payment (not scheduled)'));
    await tester.pumpAndSettle();
    await tester.tap(find.textContaining('₱500.00 left').last);
    await tester.pumpAndSettle();
    await tester.tap(find.text('Confirm payment'));
    await tester.pumpAndSettle();
    final (_, body) = api.writes.single;
    expect(body['allocationUnknown'], true);
    expect(body.containsKey('principalMinor'), false);
    expect(body['obligationId'], 'o1');
  });
}
