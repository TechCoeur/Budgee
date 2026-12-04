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
        find.textContaining('Due ₱12,000.00 · Left ₱8,000.00'),
        findsOneWidget,
      );
      expect(find.text('Projected remainder'), findsOneWidget);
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
