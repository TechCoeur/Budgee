import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/features/milestones/milestones_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class MilestonesApi extends ApiClient {
  MilestonesApi({this.paused = false})
    : super('https://example.test', () async => 'test');
  final bool paused;
  bool enabled = true;
  final writes = <String>[];

  @override
  Future<dynamic> get(String path) async => {
    'enabled': enabled,
    'paused': paused,
    'pausedReason': paused
        ? 'An upcoming bill or minimum payment is not fully covered.'
        : null,
    'progress': {
      'onTimePayments': 1,
      'nextOnTimeTarget': 5,
      'clearedDebts': 0,
      'openDebts': 2,
      'savingsContributions': 0,
      'nextContributionTarget': 1,
      'reachedGoals': 0,
      'activeGoals': 1,
    },
    'earned': enabled
        ? [
            {
              'id': 'm1',
              'code': 'on_time_payments',
              'title': 'First bill paid on time',
              'subjectId': null,
              'earnedOn': '2026-12-04',
            },
          ]
        : [],
    'rules': ['Milestones count actions, never amounts.'],
  };

  @override
  Future<dynamic> write(
    String path,
    Map<String, dynamic> body, {
    String method = 'POST',
  }) async {
    writes.add('$method $path');
    if (path == '/milestone-settings') enabled = body['enabled'] as bool;
    return {};
  }
}

Future<MilestonesApi> pump(WidgetTester tester, MilestonesApi api) async {
  await tester.pumpWidget(
    ProviderScope(
      overrides: [apiProvider.overrideWith((ref) => api)],
      child: const MaterialApp(home: MilestonesScreen()),
    ),
  );
  await tester.pumpAndSettle();
  return api;
}

void main() {
  testWidgets('evaluates on open and shows progress and milestones', (
    tester,
  ) async {
    final api = await pump(tester, MilestonesApi());
    expect(api.writes, ['POST /milestones/evaluate']);
    expect(find.text('1 bill paid on time'), findsOneWidget);
    expect(find.text('Next milestone at 5.'), findsOneWidget);
    await tester.scrollUntilVisible(
      find.text('First bill paid on time'),
      200,
      scrollable: find.byType(Scrollable).first,
    );
  });

  testWidgets('shortage shows a supportive pause notice', (tester) async {
    await pump(tester, MilestonesApi(paused: true));
    expect(find.text('Covering your bills comes first'), findsOneWidget);
  });

  testWidgets('turning milestones off hides them', (tester) async {
    final api = await pump(tester, MilestonesApi());
    await tester.tap(find.byType(Switch));
    await tester.pumpAndSettle();
    expect(api.writes, contains('PUT /milestone-settings'));
    expect(find.text('First bill paid on time'), findsNothing);
    expect(find.text('1 bill paid on time'), findsOneWidget);
  });
}
