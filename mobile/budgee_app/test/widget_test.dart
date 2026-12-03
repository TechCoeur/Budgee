import 'dart:io';
import 'dart:ui' as ui;

import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:budgee_app/app.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/core/theme.dart';
import 'package:budgee_app/features/dashboard/money_home.dart';

final plan = <String, dynamic>{
  'asOf': '2026-10-10',
  'horizonEnd': '2026-11-09',
  'safeToSpendMinor': 700000,
  'confirmedAvailableMinor': 3000000,
  'suggestedSavingsMinor': 0,
  'breakdown': {
    'reservedMinor': 0,
    'essentialsMinor': 1200000,
    'debtMinimumsMinor': 800000,
    'otherExpensesMinor': 0,
    'bufferMinor': 200000,
    'plannedSavingsMinor': 100000,
  },
  'shortages': [],
  'timeline': [],
  'assumptions': ['Expected income is projected, never confirmed cash.'],
};
void main() {
  testWidgets('unconfigured startup provides a safe branded state', (
    tester,
  ) async {
    await tester.pumpWidget(
      const ProviderScope(child: BudgeeApp(configured: false)),
    );
    await tester.pumpAndSettle();
    expect(find.text('Make room for what matters.'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });
  testWidgets(
    'dashboard separates confirmed cash, spendable cash and expected income',
    (tester) async {
      final previewPath = Platform.environment['BUDGEE_PREVIEW_PATH'];
      if (previewPath != null) {
        final loader = FontLoader('Nunito')
          ..addFont(rootBundle.load('assets/fonts/Nunito.ttf'));
        await tester.runAsync(loader.load);
        final icons = FontLoader('MaterialIcons')
          ..addFont(rootBundle.load('fonts/MaterialIcons-Regular.otf'));
        await tester.runAsync(icons.load);
      }
      final boundaryKey = GlobalKey();

      tester.view.physicalSize = const Size(390, 844);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      await tester.pumpWidget(
        ProviderScope(
          overrides: [forecastProvider.overrideWith((_) async => plan)],
          child: RepaintBoundary(
            key: boundaryKey,
            child: MaterialApp(
              debugShowCheckedModeBanner: false,
              theme: budgeeTheme(),
              home: const MoneyHome(),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('₱7,000.00'), findsOneWidget);
      expect(find.text('₱30,000.00'), findsOneWidget);
      expect(find.text('Confirmed available money'), findsOneWidget);
      expect(tester.takeException(), isNull);
      if (previewPath != null) {
        final boundary =
            boundaryKey.currentContext!.findRenderObject()
                as RenderRepaintBoundary;
        await tester.runAsync(() async {
          final image = await boundary.toImage(pixelRatio: 2);
          final bytes = await image.toByteData(format: ui.ImageByteFormat.png);
          final file = File(previewPath);
          await file.parent.create(recursive: true);
          await file.writeAsBytes(bytes!.buffer.asUint8List());
          image.dispose();
        });
      }
    },
  );
  testWidgets('shortage remains visible and extra savings are zero', (
    tester,
  ) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          goalsProvider.overrideWith((_) async => []),
          forecastProvider.overrideWith(
            (_) async => {
              ...plan,
              'shortages': [
                {'on': '2026-10-15', 'amountMinor': 10000},
              ],
            },
          ),
        ],
        child: MaterialApp(theme: budgeeTheme(), home: const MoneyHome()),
      ),
    );
    await tester.pumpAndSettle();
    await tester.scrollUntilVisible(
      find.text('Your plan has a projected shortage'),
      100,
    );
    expect(find.text('Your plan has a projected shortage'), findsOneWidget);
    await tester.tap(find.text('Goals'));
    await tester.pumpAndSettle();
    expect(find.text('₱0.00'), findsOneWidget);
    expect(
      find.text('No savings goals yet. Set a target to track progress.'),
      findsOneWidget,
    );
  });
  testWidgets('goals show recorded progress separately from guidance', (
    tester,
  ) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          forecastProvider.overrideWith(
            (_) async => {...plan, 'suggestedSavingsMinor': 50000},
          ),
          goalsProvider.overrideWith(
            (_) async => [
              {
                'id': 'goal-id',
                'name': 'Emergency fund',
                'targetMinor': 500000,
                'savedMinor': 150000,
                'plannedMinor': 30000,
                'targetOn': null,
                'status': 'Active',
              },
            ],
          ),
        ],
        child: MaterialApp(theme: budgeeTheme(), home: const MoneyHome()),
      ),
    );
    await tester.pumpAndSettle();
    await tester.tap(find.text('Goals'));
    await tester.pumpAndSettle();
    expect(find.text('₱500.00'), findsOneWidget);
    expect(find.text('Emergency fund'), findsOneWidget);
    expect(
      find.textContaining('₱1,500.00 of ₱5,000.00 recorded'),
      findsOneWidget,
    );
    expect(tester.takeException(), isNull);
  });
}
