import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/features/dashboard/payday_plan.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class PaydayApi extends ApiClient {
  PaydayApi(this.plan) : super('https://example.test', () async => 'test');
  final Map<String, dynamic> plan;
  final paths = <String>[];
  @override
  Future<dynamic> get(String path) async {
    paths.add(path);
    return plan;
  }
}

Map<String, dynamic> interval({
  String? start,
  required String end,
  bool current = false,
  int expected = 0,
  int confirmed = 0,
  int due = 0,
  List<Map<String, dynamic>> income = const [],
  List<Map<String, dynamic>> obligations = const [],
  List<Map<String, dynamic>> shortages = const [],
}) => {
  'startsOn': start,
  'endsOn': end,
  'isCurrent': current,
  'income': income,
  'expectedIncomeMinor': expected,
  'confirmedIncomeMinor': confirmed,
  'obligations': obligations,
  'totalDueMinor': due,
  'paidMinor': 0,
  'remainingDueMinor': due,
  'projectedRemainderMinor': confirmed + expected - due,
  'shortfallMinor': shortages.fold<int>(
    0,
    (sum, s) => sum + (s['shortfallMinor'] as int),
  ),
  'shortages': shortages,
};

Future<void> pump(WidgetTester tester, Map<String, dynamic> plan) async {
  await tester.pumpWidget(
    ProviderScope(
      overrides: [apiProvider.overrideWith((ref) => PaydayApi(plan))],
      child: const MaterialApp(
        home: Scaffold(body: SingleChildScrollView(child: PaydayPlanPanel())),
      ),
    ),
  );
  await tester.pumpAndSettle();
}

void main() {
  testWidgets(
    'explains a payday period without treating expected income as cash',
    (tester) async {
      await pump(tester, {
        'confirmedAvailableMinor': 0,
        'paydays': ['2026-12-10', '2026-12-25'],
        'intervals': [
          interval(
            start: '2026-12-10',
            end: '2026-12-24',
            current: true,
            expected: 2000000,
            due: 1200000,
            income: [
              {
                'name': 'Salary',
                'expectedOn': '2026-12-10',
                'expectedMinor': 2000000,
                'confirmedMinor': null,
                'status': 'expected',
              },
            ],
            obligations: [
              {
                'name': 'Groceries',
                'dueOn': '2026-12-15',
                'amountMinor': 700000,
                'paidMinor': 0,
                'overdue': false,
              },
              {
                'name': 'Loan',
                'dueOn': '2026-12-24',
                'amountMinor': 500000,
                'paidMinor': 0,
                'overdue': false,
              },
            ],
          ),
        ],
      });
      expect(find.text('By payday'), findsOneWidget);
      expect(find.text('Actual available money'), findsOneWidget);
      expect(
        find.textContaining('Set aside ₱12,000.00 · Left ₱8,000.00'),
        findsOneWidget,
      );
      expect(find.text('Left to spend after bills'), findsOneWidget);
      expect(find.textContaining('Not yet received'), findsOneWidget);
      expect(find.textContaining('Groceries'), findsOneWidget);
    },
  );

  testWidgets('shows a dated funding gap and late income', (tester) async {
    await pump(tester, {
      'confirmedAvailableMinor': 100000,
      'paydays': ['2026-12-01'],
      'intervals': [
        interval(
          start: '2026-12-01',
          end: '2026-12-31',
          current: true,
          due: 500000,
          income: [
            {
              'name': 'Salary',
              'expectedOn': '2026-12-01',
              'expectedMinor': 2000000,
              'confirmedMinor': null,
              'status': 'late',
            },
          ],
          obligations: [
            {
              'name': 'Rent',
              'dueOn': '2026-12-08',
              'amountMinor': 500000,
              'paidMinor': 0,
              'overdue': false,
            },
          ],
          shortages: [
            {'name': 'Rent', 'dueOn': '2026-12-08', 'shortfallMinor': 400000},
          ],
        ),
      ],
    });
    expect(find.text('Funding gap'), findsOneWidget);
    expect(find.textContaining('is ₱4,000.00 short'), findsOneWidget);
    expect(find.textContaining('Late, not counted'), findsOneWidget);
    expect(find.text('Projected shortage'), findsOneWidget);
  });

  testWidgets('keeps long names on one line and shows paid as a status', (
    tester,
  ) async {
    const longName =
        'BG11-a5033d45-ab7d-4b87-83fd-7dbc341ed2aa-B-expense-with-a-long-tail';
    await pump(tester, {
      'confirmedAvailableMinor': 0,
      'paydays': ['2026-10-15'],
      'intervals': [
        interval(
          start: '2026-10-15',
          end: '2026-12-09',
          current: true,
          confirmed: 2000,
          due: 2000,
          income: [
            {
              'name': 'Salary',
              'expectedOn': '2026-10-15',
              'expectedMinor': 2000,
              'confirmedMinor': 2000,
              'status': 'confirmed',
            },
          ],
          obligations: [
            {
              'name': longName,
              'kind': 'OtherExpense',
              'dueOn': '2026-10-15',
              'amountMinor': 1000,
              'paidMinor': 1000,
              'overdue': false,
            },
            {
              'name': 'Card loan',
              'kind': 'DebtMinimum',
              'dueOn': '2026-10-20',
              'amountMinor': 1000,
              'paidMinor': 400,
              'overdue': true,
            },
          ],
        ),
      ],
    });
    final name = tester.widget<Text>(find.text(longName));
    expect(name.maxLines, 1);
    expect(name.overflow, TextOverflow.ellipsis);
    expect(find.textContaining('(paid'), findsNothing);
    expect(find.textContaining('Paid'), findsOneWidget);
    expect(find.textContaining('₱4.00 paid'), findsOneWidget);
    expect(find.textContaining('Received'), findsOneWidget);
    expect(find.byIcon(Icons.account_balance_outlined), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('BG-64 shows the total to set aside with a breakdown', (
    tester,
  ) async {
    await pump(tester, {
      'confirmedAvailableMinor': 0,
      'paydays': ['2026-12-10'],
      'intervals': [
        {
          ...interval(
            start: '2026-12-10',
            end: '2026-12-24',
            current: true,
            expected: 3000000,
            due: 1200000,
            obligations: [
              {
                'name': 'Internet',
                'kind': 'EssentialExpense',
                'type': 'bills',
                'dueOn': '2026-12-01',
                'amountMinor': 150000,
                'paidMinor': 0,
                'overdue': true,
                'carriedOver': true,
              },
              {
                'name': 'Visa',
                'kind': 'DebtMinimum',
                'type': 'cards',
                'dueOn': '2026-12-15',
                'amountMinor': 1050000,
                'paidMinor': 0,
                'overdue': false,
              },
            ],
          ),
          'toSetAsideMinor': 1200000,
          'carriedOverMinor': 150000,
          'payables': [
            {'type': 'bills', 'remainingMinor': 150000, 'count': 1},
            {'type': 'cards', 'remainingMinor': 1050000, 'count': 1},
          ],
        },
      ],
    });
    expect(find.text('To set aside'), findsOneWidget);
    expect(find.text('₱12,000.00'), findsOneWidget);
    expect(find.text('   Bills'), findsOneWidget);
    expect(find.text('   Card dues'), findsOneWidget);
    expect(find.text('   Includes carried over from earlier'), findsOneWidget);
    expect(find.textContaining('Carried over, overdue'), findsOneWidget);
    expect(find.byIcon(Icons.credit_card), findsOneWidget);
    expect(find.text('Left to spend after bills'), findsOneWidget);
  });

  testWidgets('prompts to mark a payday when none exist', (tester) async {
    await pump(tester, {
      'confirmedAvailableMinor': 0,
      'paydays': <String>[],
      'intervals': [interval(end: '2027-01-31', current: true)],
    });
    expect(
      find.textContaining('Add an income source marked as a payday'),
      findsOneWidget,
    );
  });
}
