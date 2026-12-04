import 'package:budgee_app/core/authentication.dart';
import 'package:budgee_app/features/authentication/login_screen.dart';
import 'package:budgee_app/features/install/install_guide.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class SignedOut extends Authentication {
  @override
  AuthSnapshot build() => const AuthSnapshot();
}

Future<void> openGuide(WidgetTester tester) async {
  await tester.pumpWidget(
    ProviderScope(
      overrides: [authenticationProvider.overrideWith(SignedOut.new)],
      child: const MaterialApp(home: LoginScreen(showInstallGuide: true)),
    ),
  );
  await tester.pumpAndSettle();
  await tester.ensureVisible(find.text('Use Budgee on your phone'));
  await tester.tap(find.text('Use Budgee on your phone'));
  await tester.pumpAndSettle();
}

void main() {
  test('the QR points at the stable PWA, never a commit preview', () {
    final url = Uri.parse(stablePwaUrl);
    expect(url.scheme, 'https');
    expect(url.host, 'budgee-1be.pages.dev');
  });

  testWidgets('guide shows QR, copyable URL and both device steps', (
    tester,
  ) async {
    final semantics = tester.ensureSemantics();
    await openGuide(tester);
    expect(find.byType(QrCodeView), findsOneWidget);
    expect(
      find.bySemanticsLabel('QR code for $stablePwaUrl'),
      findsOneWidget,
    );
    expect(find.text(stablePwaUrl), findsOneWidget);
    expect(find.text('iPhone (Safari)'), findsOneWidget);
    expect(find.text('Android (Chrome)'), findsOneWidget);
    expect(find.textContaining('not an App Store'), findsOneWidget);

    String? copied;
    tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
      SystemChannels.platform,
      (call) async {
        if (call.method == 'Clipboard.setData') {
          copied = (call.arguments as Map)['text'] as String;
        }
        return null;
      },
    );
    await tester.tap(find.byTooltip('Copy link'));
    await tester.pumpAndSettle();
    expect(copied, stablePwaUrl);
    expect(find.text('Link copied'), findsOneWidget);

    await tester.tap(find.text('Close'));
    await tester.pumpAndSettle();
    expect(find.byType(QrCodeView), findsNothing);
    semantics.dispose();
  });

  testWidgets('guide fits a small phone with large text', (tester) async {
    tester.view.physicalSize = const Size(320, 640);
    tester.view.devicePixelRatio = 1;
    tester.platformDispatcher.textScaleFactorTestValue = 1.6;
    addTearDown(tester.view.reset);
    addTearDown(tester.platformDispatcher.clearTextScaleFactorTestValue);
    await openGuide(tester);
    expect(tester.takeException(), isNull);
    expect(find.byType(QrCodeView), findsOneWidget);
  });
}
