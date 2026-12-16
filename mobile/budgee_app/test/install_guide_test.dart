import 'package:budgee_app/core/authentication.dart';
import 'package:budgee_app/features/authentication/login_screen.dart';
import 'package:budgee_app/features/install/install_context.dart';
import 'package:budgee_app/features/install/install_guide.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class SignedOut extends Authentication {
  @override
  AuthSnapshot build() => const AuthSnapshot();
}

Future<void> showLogin(
  WidgetTester tester, [
  InstallContext context = InstallContext.desktopBrowser,
]) async {
  await tester.pumpWidget(
    ProviderScope(
      overrides: [
        authenticationProvider.overrideWith(SignedOut.new),
        installContextProvider.overrideWithValue(context),
      ],
      child: const MaterialApp(home: LoginScreen()),
    ),
  );
  await tester.pumpAndSettle();
}

Future<void> openGuide(WidgetTester tester) async {
  await showLogin(tester);
  await tester.ensureVisible(find.text('Use Budgee on your phone'));
  await tester.tap(find.text('Use Budgee on your phone'));
  await tester.pumpAndSettle();
}

void main() {
  test('the QR points at the stable PWA, never a commit preview', () {
    final url = Uri.parse(stablePwaUrl);
    expect(url.scheme, 'https');
    expect(url.host, 'budgeeapp.techcoeur.com');
  });

  testWidgets('guide shows QR, copyable URL and both device steps', (
    tester,
  ) async {
    final semantics = tester.ensureSemantics();
    await openGuide(tester);
    expect(find.byType(QrCodeView), findsOneWidget);
    expect(find.bySemanticsLabel('QR code for $stablePwaUrl'), findsOneWidget);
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

  testWidgets('installed Home Screen app shows no install link or QR', (
    tester,
  ) async {
    await showLogin(tester, InstallContext.installed);
    expect(find.text('Use Budgee on your phone'), findsNothing);
    expect(find.text('Add Budgee to your Home Screen'), findsNothing);
    expect(find.byType(QrCodeView), findsNothing);
    expect(find.text('Sign in'), findsOneWidget);
  });

  testWidgets('phone browser offers Home Screen steps without a QR code', (
    tester,
  ) async {
    await showLogin(tester, InstallContext.mobileBrowser);
    expect(find.text('Use Budgee on your phone'), findsNothing);
    await tester.ensureVisible(find.text('Add Budgee to your Home Screen'));
    await tester.tap(find.text('Add Budgee to your Home Screen'));
    await tester.pumpAndSettle();
    expect(find.byType(HomeScreenGuide), findsOneWidget);
    expect(find.byType(QrCodeView), findsNothing);
    expect(find.text('Tap Share, then Add to Home Screen.'), findsOneWidget);
    expect(find.textContaining('not an App Store'), findsOneWidget);
  });

  test('browser classification', () {
    const iphone =
        'Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1';
    const android =
        'Mozilla/5.0 (Linux; Android 15; Pixel 9) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Mobile Safari/537.36';
    const mac =
        'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Safari/605.1.15';
    const windows =
        'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36';
    expect(classifyBrowser(iphone, 5), InstallContext.mobileBrowser);
    expect(classifyBrowser(android, 5), InstallContext.mobileBrowser);
    expect(classifyBrowser(mac, 5), InstallContext.mobileBrowser); // iPadOS
    expect(classifyBrowser(mac, 0), InstallContext.desktopBrowser);
    expect(classifyBrowser(windows, 0), InstallContext.desktopBrowser);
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
