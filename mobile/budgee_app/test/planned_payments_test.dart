import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/features/planned/planned_payments_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class PlansApi extends ApiClient {
  PlansApi(this.plans) : super('https://example.test', () async => 'test');
  final List<dynamic> plans;
  final writes = <(String, Map<String, dynamic>)>[];
  @override
  Future<dynamic> get(String path) async => plans;
  @override
  Future<dynamic> write(
    String path,
    Map<String, dynamic> body, {
    String method = 'POST',
  }) async {
    writes.add((path, body));
    return {'id': 'x'};
  }
}

Map<String, dynamic> plan({String status = 'Active'}) => {
  'id': 'p1',
  'name': 'Pay Car loan',
  'targetKind': 'Debt',
  'debtId': 'd1',
  'obligationId': null,
  'targetName': 'Car loan',
  'targetMinor': 3000000,
  'targetOn': '2027-01-15',
  'startOn': '2026-12-06',
  'mode': 'Even',
  'fixedMinor': null,
  'status': status,
  'accumulatedMinor': 1000000,
  'remainingMinor': 2000000,
  'fixedFallsShort': false,
  'slots': [
    {'on': '2026-12-06', 'amountMinor': 1000000, 'accumulated': true},
    {'on': '2026-12-15', 'amountMinor': 1000000, 'accumulated': false},
    {'on': '2026-12-31', 'amountMinor': 1000000, 'accumulated': false},
  ],
  'interestSavedMinor': 45000,
};

Future<PlansApi> pump(WidgetTester tester, List<dynamic> plans) async {
  final api = PlansApi(plans);
  await tester.pumpWidget(
    ProviderScope(
      overrides: [apiProvider.overrideWith((ref) => api)],
      child: const MaterialApp(home: PlannedPaymentsScreen()),
    ),
  );
  await tester.pumpAndSettle();
  return api;
}

void main() {
  testWidgets('shows progress, the per-payday schedule and interest saved', (
    tester,
  ) async {
    await pump(tester, [plan()]);
    expect(find.text('Pay Car loan'), findsOneWidget);
    expect(find.textContaining('Set aside so far ₱10,000.00'), findsOneWidget);
    expect(find.textContaining('₱20,000.00 to go'), findsOneWidget);
    expect(find.byType(LinearProgressIndicator), findsOneWidget);
    expect(find.textContaining('interest saved ₱450.00'), findsOneWidget);
    expect(find.text('Record payment'), findsOneWidget);
  });

  testWidgets('cancelling asks first and then releases the set-aside', (
    tester,
  ) async {
    final api = await pump(tester, [plan()]);
    await tester.tap(find.text('Cancel plan'));
    await tester.pumpAndSettle();
    expect(find.textContaining('goes back to safe-to-spend'), findsOneWidget);
    await tester.tap(find.widgetWithText(FilledButton, 'Cancel plan'));
    await tester.pumpAndSettle();
    expect(api.writes.single.$1, '/planned-payments/p1/cancel');
  });

  testWidgets('a paid plan has no actions', (tester) async {
    await pump(tester, [plan(status: 'Completed')]);
    expect(find.text('Paid'), findsOneWidget);
    expect(find.text('Record payment'), findsNothing);
  });
}
