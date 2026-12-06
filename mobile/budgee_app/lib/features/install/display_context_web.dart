// ignore_for_file: avoid_web_libraries_in_flutter, deprecated_member_use
import 'dart:html' as html;
import 'dart:js_interop';

import 'install_context.dart';

/// Safari only; undefined elsewhere.
@JS('navigator.standalone')
external JSBoolean? get _iosStandalone;

/// Standalone detection uses the display-mode media query (Android, desktop,
/// iOS 16.4+) and Safari's `navigator.standalone` (older iOS). Any failure
/// falls back to browser guidance, never to a native-app claim.
InstallContext detectInstallContext() {
  try {
    bool media(String query) => html.window.matchMedia(query).matches;
    final iosStandalone = _iosStandalone?.toDart ?? false;
    if (iosStandalone ||
        media('(display-mode: standalone)') ||
        media('(display-mode: fullscreen)') ||
        media('(display-mode: minimal-ui)') ||
        media('(display-mode: window-controls-overlay)')) {
      return InstallContext.installed;
    }
    final agent = html.window.navigator.userAgent;
    final touchPoints = html.window.navigator.maxTouchPoints ?? 0;
    return classifyBrowser(agent, touchPoints);
  } catch (_) {
    return InstallContext.desktopBrowser;
  }
}
