// ignore_for_file: avoid_web_libraries_in_flutter, deprecated_member_use
import 'dart:html' as html;

/// Replaces the current history entry so a one-time recovery token is not
/// kept in the address bar, history, bookmarks or a shared screenshot.
void replaceBrowserLocation(String path) {
  try {
    html.window.history.replaceState(null, '', path);
  } catch (_) {
    // Older browsers without History API: the token is still single-use.
  }
}
