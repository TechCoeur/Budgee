import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/features/reminders/notices_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class NoticesApi extends ApiClient {
  NoticesApi() : super('https://example.test', () async => 'test');
  final writes = <String>[];
  final bodies = <Map<String, dynamic>>[];
  var notices = <Map<String, dynamic>>[
    {
      'id': 'n1',
      'kind': 'PaymentDue',
      'subjectId': 'o1',
      'on': '2026-12-05',
      'title': 'Payment due tomorrow',
      'message': 'Open Budgee to review the payment.',
      'createdAt': '2026-12-04T00:00:00Z',
      'read': false,
    },
  ];

  @override
  Future<dynamic> get(String path) async => path == '/reminder-settings'
      ? {
          'paymentDueEnabled': true,
          'shortageEnabled': true,
          'weeklyReportEnabled': true,
          'leadDays': 2,
        }
      : notices;

  @override
  Future<dynamic> write(
    String path,
    Map<String, dynamic> body, {
    String method = 'POST',
  }) async {
    writes.add('$method $path');
    bodies.add(body);
    if (path.endsWith('/dismiss')) notices = [];
    return {'id': 'n1'};
  }
}

Widget app(NoticesApi api, Widget home) => ProviderScope(
  overrides: [apiProvider.overrideWith((ref) => api)],
  child: MaterialApp(home: home),
);

void main() {
  testWidgets('bell shows unread count and generic reminders', (tester) async {
    final api = NoticesApi();
    await tester.pumpWidget(
      app(api, Scaffold(appBar: AppBar(actions: const [NoticesButton()]))),
    );
    await tester.pumpAndSettle();
    expect(find.byTooltip('Reminders, 1 unread'), findsOneWidget);
    await tester.tap(find.byTooltip('Reminders, 1 unread'));
    await tester.pumpAndSettle();
    expect(find.text('Payment due tomorrow'), findsOneWidget);
    await tester.tap(find.byTooltip('Dismiss'));
    await tester.pumpAndSettle();
    expect(api.writes, ['POST /notices/n1/dismiss']);
    expect(find.text('You are all caught up.'), findsOneWidget);
  });

  testWidgets('turning off a reminder type saves preferences', (tester) async {
    final api = NoticesApi();
    await tester.pumpWidget(app(api, const ReminderSettingsScreen()));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Possible shortage'));
    await tester.pumpAndSettle();
    expect(api.writes, ['PUT /reminder-settings']);
    expect(api.bodies.single['shortageEnabled'], false);
    expect(api.bodies.single['paymentDueEnabled'], true);
  });
}
