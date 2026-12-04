import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/features/affordability/affordability_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class SimulationApi extends ApiClient {
  SimulationApi(this.response)
    : super('https://example.test', () async => 'test');
  final Map<String, dynamic> response;
  final gets = <String>[];
  final writes = <String>[];

  @override
  Future<dynamic> get(String path) async {
    gets.add(path);
    return response;
  }

  @override
  Future<dynamic> write(
    String path,
    Map<String, dynamic> body, {
    String method = 'POST',
  }) async {
    writes.add(path);
    return {};
  }
}

Map<String, dynamic> atRisk({String plan = 'none'}) => {
  'acceptedPlan': plan,
  'result': {
    'purchaseMinor': 50000,
    'purchaseOn': '2026-10-10',
    'status': 'AtRisk',
    'safeToSpendBeforeMinor': 20000,
    'safeToSpendAfterMinor': 0,
    'protectedFundsUsedMinor': 30000,
    'affected': [
      {
        'obligationId': 'b1',
        'name': 'Rent',
        'kind': 'EssentialExpense',
        'on': '2026-10-13',
        'deficitMinor': 30000,
        'addedDeficitMinor': 30000,
      },
    ],
    'explanation': [
      'Rent on 2026-10-13 would be ₱300.00 short.',
      'Expected income later does not count as money you have today.',
    ],
    'assumptions': ['This is a preview only.'],
  },
};

Future<SimulationApi> pump(
  WidgetTester tester,
  Map<String, dynamic> body,
) async {
  final api = SimulationApi(body);
  await tester.pumpWidget(
    ProviderScope(
      overrides: [apiProvider.overrideWith((ref) => api)],
      child: MaterialApp(
        home: AffordabilityScreen(today: DateTime(2026, 10, 10)),
      ),
    ),
  );
  return api;
}

void main() {
  testWidgets('shows the affected bill, date and deficit without writing', (
    tester,
  ) async {
    final api = await pump(tester, atRisk());
    await tester.enterText(find.byType(TextFormField).first, '500');
    await tester.tap(find.text('Check'));
    await tester.pumpAndSettle();
    expect(api.gets, [
      '/simulations/affordability?amountMinor=50000&on=2026-10-10',
    ]);
    expect(api.writes, isEmpty);
    expect(find.text('This would leave a payment short'), findsOneWidget);
    await tester.scrollUntilVisible(
      find.text('Rent'),
      200,
      scrollable: find.byType(Scrollable).first,
    );
    expect(find.textContaining('short by ₱300.00'), findsOneWidget);
  });

  testWidgets('rejects a zero amount before calling the API', (tester) async {
    final api = await pump(tester, atRisk());
    await tester.enterText(find.byType(TextFormField).first, '0');
    await tester.tap(find.text('Check'));
    await tester.pumpAndSettle();
    expect(find.text('Enter an amount above zero.'), findsOneWidget);
    expect(api.gets, isEmpty);
  });

  testWidgets('flags a stale accepted plan', (tester) async {
    await pump(tester, atRisk(plan: 'stale'));
    await tester.enterText(find.byType(TextFormField).first, '500');
    await tester.tap(find.text('Check'));
    await tester.pumpAndSettle();
    expect(find.text('Your accepted plan is out of date'), findsOneWidget);
  });
}
