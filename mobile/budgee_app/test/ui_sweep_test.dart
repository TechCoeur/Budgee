import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/branding.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/core/theme.dart';
import 'package:budgee_app/features/install/install_guide.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  group('budgeeRetry', () {
    test('retries a lost connection or server error twice', () {
      const offline = ApiFailure('Could not connect.');
      const serverError = ApiFailure('Server error.', status: 503);
      expect(budgeeRetry(0, offline), const Duration(seconds: 1));
      expect(budgeeRetry(1, serverError), const Duration(seconds: 2));
      expect(budgeeRetry(2, offline), isNull);
    });

    test('shows a rejected request at once instead of spinning', () {
      for (final status in [400, 401, 403, 404, 409, 423]) {
        expect(budgeeRetry(0, ApiFailure('No.', status: status)), isNull);
      }
      expect(budgeeRetry(0, StateError('bug')), isNull);
    });
  });

  testWidgets(
    'a logo that fails to load keeps its space, with no broken image',
    (tester) async {
      await tester.pumpWidget(
        const MaterialApp(
          home: Center(
            child: BrandImage(
              'assets/brand/missing.png',
              width: 68,
              height: 68,
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(tester.takeException(), isNull);
      expect(tester.getSize(find.byType(BrandImage)), const Size(68, 68));
    },
  );

  testWidgets('install steps use only characters the bundled fonts have', (
    tester,
  ) async {
    await tester.pumpWidget(
      MaterialApp(
        theme: budgeeTheme(),
        home: Builder(
          builder: (context) => TextButton(
            onPressed: () => showHomeScreenGuide(context),
            child: const Text('open'),
          ),
        ),
      ),
    );
    await tester.tap(find.text('open'));
    await tester.pumpAndSettle();
    expect(find.textContaining('three-dot menu'), findsWidgets);
    expect(find.textContaining('⋮'), findsNothing);
  });

  test('long helper and error text wraps instead of being cut off', () {
    final fields = budgeeTheme().inputDecorationTheme;
    expect(fields.helperMaxLines, greaterThanOrEqualTo(2));
    expect(fields.errorMaxLines, greaterThanOrEqualTo(2));
  });
}
