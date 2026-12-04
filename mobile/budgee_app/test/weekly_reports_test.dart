import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/features/reports/weekly_reports_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class ReportsApi extends ApiClient {
  ReportsApi(this.reports) : super('https://example.test', () async => 'test');
  final List<Map<String, dynamic>> reports;
  final writes = <String>[];

  @override
  Future<dynamic> get(String path) async => reports;

  @override
  Future<dynamic> write(
    String path,
    Map<String, dynamic> body, {
    String method = 'POST',
  }) async {
    writes.add(path);
    return {'id': 'r1'};
  }
}

Map<String, dynamic> report() => {
  'id': 'r1',
  'weekStart': '2026-11-23',
  'weekEnd': '2026-11-29',
  'incomeReceivedMinor': 0,
  'expensePaymentsMinor': 200000,
  'debtPaymentsMinor': 0,
  'debtPrincipalMinor': 0,
  'debtInterestMinor': 0,
  'debtFeesMinor': 0,
  'debtUnallocatedMinor': 0,
  'correctionsMinor': 1000,
  'netOutflowMinor': 199000,
  'savingsContributedMinor': 0,
  'savingsCorrectedMinor': 0,
  'paymentCount': 2,
  'correctionCount': 1,
  'detail': {
    'correctionPolicy': 'Corrections reduce outflow in the week confirmed.',
    'reconciliation': {
      'grossPaymentsMinor': 200000,
      'correctionsMinor': 1000,
      'netOutflowMinor': 199000,
    },
    'corrections': [
      {
        'kind': 'Reversal',
        'category': 'Expense',
        'amountMinor': 1000,
        'originalActualOn': '2026-11-24',
        'originalInThisWeek': true,
      },
    ],
    'projection': {
      'asOf': '2026-11-30',
      'through': '2026-12-06',
      'expectedIncomeMinor': 300000,
      'expectedIncome': [],
      'upcomingObligationsMinor': 0,
      'upcomingObligations': [],
      'shortages': [],
    },
    'nextActions': [
      {
        'code': 'PAY_UPCOMING',
        'count': 1,
        'message': 'Check the payments due in the next 7 days.',
      },
    ],
  },
};

void main() {
  testWidgets('history lists reports and can request last week', (
    tester,
  ) async {
    final api = ReportsApi([report()]);
    await tester.pumpWidget(
      ProviderScope(
        overrides: [apiProvider.overrideWith((ref) => api)],
        child: const MaterialApp(home: WeeklyReportsScreen()),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.textContaining('Net spending ₱1,990.00'), findsOneWidget);
    await tester.tap(find.text("Get last week's report"));
    await tester.pumpAndSettle();
    expect(api.writes, ['/reports/weekly/latest']);
  });

  testWidgets('detail keeps expected income in a labelled projection', (
    tester,
  ) async {
    await tester.pumpWidget(MaterialApp(home: WeeklyReportDetail(report())));
    await tester.pumpAndSettle();
    expect(find.text('What happened'), findsOneWidget);
    expect(find.text('Expense payments'), findsOneWidget);
    expect(find.text('₱2,000.00'), findsOneWidget);
    await tester.scrollUntilVisible(
      find.text('Reversal of expense payment'),
      200,
    );
    await tester.scrollUntilVisible(find.text('Coming up (projection)'), 200);
    await tester.scrollUntilVisible(find.text('Expected income'), 200);
    expect(find.text('₱3,000.00'), findsOneWidget);
    await tester.scrollUntilVisible(
      find.text('Check the payments due in the next 7 days.'),
      200,
    );
  });
}
