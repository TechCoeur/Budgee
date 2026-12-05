import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/features/debt_strategy/debt_strategy_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

Map<String, dynamic> debt(
  String name,
  int order, {
  int? bps = 1200,
  String? month = '2027-06',
  List<String> missing = const [],
}) => {
  'debtId': name,
  'name': name,
  'order': order,
  'balanceMinor': 500000,
  'annualRateBps': bps,
  'monthlyMinimumMinor': 20000,
  'payoffMonths': month == null ? null : 6,
  'payoffMonth': month,
  'interestMinor': month == null ? null : 1000,
  'missing': missing,
};

class StrategyApi extends ApiClient {
  StrategyApi() : super('https://example.test', () async => 'test');
  final gets = <String>[];
  final writes = <String>[];

  @override
  Future<dynamic> get(String path) async {
    gets.add(path);
    final avalanche = path.contains('Avalanche');
    return {
      'strategy': avalanche ? 'Avalanche' : 'Snowball',
      'suggestedExtraNowMinor': 150000,
      'safetyReason': 'Safe to spend after protecting bills.',
      'projectionAvailable': !avalanche,
      'debtFreeMonth': avalanche ? null : '2027-06',
      'debtFreeMonths': avalanche ? null : 6,
      'totalInterestMinor': avalanche ? null : 2000,
      'debts': avalanche
          ? [
              debt('Card', 1, month: null),
              debt(
                'Family',
                2,
                bps: null,
                month: null,
                missing: ['Interest rate is unknown.'],
              ),
            ]
          : [debt('Loan', 1), debt('Card', 2)],
      'assumptions': ['Estimates only.'],
    };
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

void main() {
  testWidgets('switching strategy reorders debts and flags missing terms', (
    tester,
  ) async {
    final api = StrategyApi();
    await tester.pumpWidget(
      ProviderScope(
        overrides: [apiProvider.overrideWith((ref) => api)],
        child: const MaterialApp(home: DebtStrategyScreen()),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.text('₱1,500.00'), findsOneWidget);
    expect(find.textContaining('Toward Loan'), findsOneWidget);
    expect(find.text('Jun 2027'), findsOneWidget);

    await tester.tap(find.text('Avalanche'));
    await tester.pumpAndSettle();
    expect(
      api.gets.last,
      '/debts/strategy?strategy=Avalanche&monthlyExtraMinor=0',
    );
    expect(find.text('Payoff dates need more details'), findsOneWidget);
    await tester.scrollUntilVisible(
      find.textContaining('Interest rate is unknown.'),
      200,
      scrollable: find.byType(Scrollable).first,
    );
    expect(api.writes, isEmpty);
  });

  testWidgets('monthly extra is sent in centavos', (tester) async {
    final api = StrategyApi();
    await tester.pumpWidget(
      ProviderScope(
        overrides: [apiProvider.overrideWith((ref) => api)],
        child: const MaterialApp(home: DebtStrategyScreen()),
      ),
    );
    await tester.pumpAndSettle();
    await tester.enterText(find.byType(TextField), '250.50');
    await tester.tap(find.text('Update'));
    await tester.pumpAndSettle();
    expect(
      api.gets.last,
      '/debts/strategy?strategy=Snowball&monthlyExtraMinor=25050',
    );
  });
}
