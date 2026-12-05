import 'dart:io';
import 'dart:ui' as ui;

import 'package:budgee_app/core/authentication.dart';
import 'package:budgee_app/core/branding.dart';
import 'package:budgee_app/core/theme.dart';
import 'package:budgee_app/features/authentication/login_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class _SignedOut extends Authentication {
  @override
  AuthSnapshot build() => const AuthSnapshot();
}

double contrast(Color a, Color b) {
  final x = a.computeLuminance(), y = b.computeLuminance();
  return ((x > y ? x : y) + 0.05) / ((x > y ? y : x) + 0.05);
}

void main() {
  for (final brightness in Brightness.values) {
    test('$brightness text roles meet AA contrast on their surfaces', () {
      final theme = budgeeTheme(brightness: brightness);
      final s = theme.colorScheme;
      for (final pair in [
        (s.onSurface, s.surface),
        (s.onSurfaceVariant, s.surface),
        (s.onSurfaceVariant, s.surfaceContainerLow),
        (s.primary, s.surface),
        (s.onPrimary, s.primary),
        (s.onPrimaryContainer, s.primaryContainer),
        (s.onSecondary, s.secondary),
        (s.error, s.surface),
        (s.onErrorContainer, s.errorContainer),
        (s.onTertiaryContainer, s.tertiaryContainer),
      ]) {
        expect(
          contrast(pair.$1, pair.$2),
          greaterThanOrEqualTo(4.5),
          reason: '$pair',
        );
      }
      expect(theme.textTheme.headlineSmall!.fontFamily, 'Poppins');
      expect(theme.textTheme.bodyMedium!.fontFamily, 'Inter');
    });

    testWidgets('$brightness sign-in fits narrow screens with large text', (
      tester,
    ) async {
      final semantics = tester.ensureSemantics();
      tester.view.physicalSize = const Size(320, 740);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final preview = Platform.environment['BUDGEE_BRAND_PREVIEW_DIR'];
      if (preview != null) {
        for (final entry in {
          'Inter': 'assets/fonts/inter/Inter.ttf',
          'Poppins': 'assets/fonts/poppins/Poppins-Bold.ttf',
          'MaterialIcons': 'fonts/MaterialIcons-Regular.otf',
        }.entries) {
          final loader = FontLoader(entry.key)
            ..addFont(rootBundle.load(entry.value));
          await tester.runAsync(loader.load);
        }
      }
      final key = GlobalKey();
      await tester.pumpWidget(
        ProviderScope(
          overrides: [authenticationProvider.overrideWith(_SignedOut.new)],
          child: RepaintBoundary(
            key: key,
            child: MaterialApp(
              debugShowCheckedModeBanner: false,
              theme: budgeeTheme(brightness: brightness),
              builder: (context, child) => MediaQuery(
                data: MediaQuery.of(context)
                    .copyWith(textScaler: const TextScaler.linear(2)),
                child: child!,
              ),
              home: const LoginScreen(),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text(budgeeTagline), findsOneWidget);
      expect(find.bySemanticsLabel('Budgee'), findsOneWidget);
      await tester.ensureVisible(find.text('Create an account'));
      await tester.pumpAndSettle();
      expect(tester.takeException(), isNull);
      if (preview != null) {
        // Capture ordinary phone text separately for visual review.
        await tester.pumpWidget(
          ProviderScope(
            overrides: [authenticationProvider.overrideWith(_SignedOut.new)],
            child: RepaintBoundary(
              key: key,
              child: MaterialApp(
                debugShowCheckedModeBanner: false,
                theme: budgeeTheme(brightness: brightness),
                home: const LoginScreen(),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();
        await tester.runAsync(() async {
          final context = tester.element(find.byType(LoginScreen));
          await precacheImage(
            const AssetImage('assets/brand/budgee-symbol.png'),
            context,
          );
          if (!context.mounted) return;
          await precacheImage(
            const AssetImage('assets/brand/TechCoeur.png'),
            context,
          );
        });
        await tester.pumpAndSettle();
        await tester.runAsync(() async {
          final boundary =
              key.currentContext!.findRenderObject() as RenderRepaintBoundary;
          final image = await boundary.toImage(pixelRatio: 2);
          final bytes = await image.toByteData(format: ui.ImageByteFormat.png);
          final file = File('$preview/sign-in-${brightness.name}.png');
          await file.parent.create(recursive: true);
          await file.writeAsBytes(bytes!.buffer.asUint8List());
          image.dispose();
        });
      }
      semantics.dispose();
    });
  }
}
