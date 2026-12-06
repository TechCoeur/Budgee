import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'display_context.dart';

/// BG-59: which install guidance, if any, the sign-in screen offers.
enum InstallContext {
  /// Launched from the Home Screen (standalone PWA) or a native build.
  installed,

  /// A phone or tablet browser: show how to add this web app to the Home
  /// Screen. No QR code, which is meant for another device.
  mobileBrowser,

  /// A desktop browser: keep the QR code and stable PWA link.
  desktopBrowser,
}

final installContextProvider = Provider<InstallContext>(
  (ref) => detectInstallContext(),
);

/// Classifies a non-standalone browser. iPadOS Safari reports a Mac user
/// agent, so a touch-capable "Macintosh" counts as a mobile device.
InstallContext classifyBrowser(String userAgent, int maxTouchPoints) {
  final mobile =
      RegExp(
        r'iPhone|iPad|iPod|Android',
        caseSensitive: false,
      ).hasMatch(userAgent) ||
      (userAgent.contains('Macintosh') && maxTouchPoints > 1);
  return mobile ? InstallContext.mobileBrowser : InstallContext.desktopBrowser;
}
