// The public PDF is served by the same origin as the Flutter web build.
// ignore_for_file: avoid_web_libraries_in_flutter, deprecated_member_use
import 'dart:html' as html;
import 'dart:ui_web' as ui_web;

import 'package:flutter/material.dart';

final Set<String> _registered = {};

Widget guideViewer(String url) {
  final viewType = 'budgee-guide-${url.hashCode}';
  if (_registered.add(viewType)) {
    ui_web.platformViewRegistry.registerViewFactory(
      viewType,
      (int id) => html.IFrameElement()
        ..src = url
        ..title = 'Budgee User Guide PDF'
        ..style.border = '0'
        ..style.width = '100%'
        ..style.height = '100%'
        ..setAttribute('aria-label', 'Budgee User Guide PDF'),
    );
  }
  return HtmlElementView(viewType: viewType);
}

void openGuide(String url, {bool download = false}) {
  if (download) {
    final link = html.AnchorElement(href: url)
      ..download = 'Budgee-User-Guide.pdf';
    link.click();
  } else {
    html.window.open(url, '_blank');
  }
}
