import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/features/bills/bills_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class BillsApi extends ApiClient {
  BillsApi(this.bills) : super('https://example.test', () async => 'test');
  final List<dynamic> bills;
  final writes = <(String, Map<String, dynamic>, String)>[];
  @override
  Future<dynamic> get(String path) async => bills;
  @override
  Future<dynamic> write(
    String path,
    Map<String, dynamic> body, {
    String method = 'POST',
  }) async {
    writes.add((path, body, method));
    return {'id': 'new'};
  }
}

Future<BillsApi> pump(WidgetTester tester, List<dynamic> bills) async {
  final api = BillsApi(bills);
  await tester.pumpWidget(
    ProviderScope(
      overrides: [apiProvider.overrideWith((ref) => api)],
      child: const MaterialApp(home: BillsScreen()),
    ),
  );
  await tester.pumpAndSettle();
  return api;
}

void main() {
  testWidgets('lists bills apart from debts with their next due date', (
    tester,
  ) async {
    await pump(tester, [
      {
        'id': 'b1',
        'name': 'Meralco',
        'category': 'Utilities',
        'amountMinor': 250000,
        'isVariable': true,
        'frequency': 'Monthly',
        'active': true,
        'nextId': 'b1',
        'nextDueOn': '2026-12-15',
        'nextRemainingMinor': 250000,
        'lastPaidOn': '2026-11-15',
        'overdueCount': 0,
      },
    ]);
    expect(find.text('Bills & obligations'), findsOneWidget);
    expect(find.textContaining('no balance to pay down'), findsOneWidget);
    expect(find.text('Meralco'), findsOneWidget);
    expect(find.textContaining('Utilities · Next due'), findsOneWidget);
    expect(find.textContaining('Estimate'), findsOneWidget);
    expect(find.text('₱2,500.00'), findsOneWidget);
    expect(find.byIcon(Icons.bolt_outlined), findsOneWidget);
  });

  testWidgets('adds a monthly bill with a category', (tester) async {
    final api = await pump(tester, []);
    expect(find.textContaining('No bills yet'), findsOneWidget);
    await tester.tap(find.text('Add bill'));
    await tester.pumpAndSettle();
    await tester.enterText(find.widgetWithText(TextFormField, 'Name'), 'Rent');
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Amount (PHP)'),
      '12000',
    );
    await tester.tap(find.text('Utilities'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Rent or mortgage').last);
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.text('Save'));
    await tester.tap(find.text('Save'));
    await tester.pumpAndSettle();
    final (path, body, method) = api.writes.single;
    expect((path, method), ('/bills', 'POST'));
    expect(body['category'], 'Rent or mortgage');
    expect(body['amountMinor'], 1200000);
    expect(body['frequency'], 'Monthly');
  });
}
