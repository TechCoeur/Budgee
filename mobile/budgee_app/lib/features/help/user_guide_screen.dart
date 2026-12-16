import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;

import 'guide_platform.dart';

/// A public, versioned static asset. Bump the query when the PDF changes.
const guideVersion = '1.0.0';
const guidePath = 'guide/Budgee-User-Guide.pdf';

class UserGuideScreen extends StatefulWidget {
  const UserGuideScreen({super.key});

  @override
  State<UserGuideScreen> createState() => _UserGuideScreenState();
}

class _UserGuideScreenState extends State<UserGuideScreen> {
  int _attempt = 0;
  late Future<bool> _available = _check();

  String get _url => '${Uri.base.resolve(guidePath)}?v=$guideVersion';

  Future<bool> _check() async {
    try {
      final response = await http
          .head(Uri.parse(_url))
          .timeout(const Duration(seconds: 10));
      return response.statusCode == 200 &&
          (response.headers['content-type'] ?? '').contains('application/pdf');
    } catch (_) {
      return false;
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('User Guide')),
    body: Column(
      children: [
        Padding(
          padding: const EdgeInsets.all(12),
          child: Wrap(
            alignment: WrapAlignment.center,
            spacing: 8,
            children: [
              OutlinedButton.icon(
                onPressed: () => openGuide(_url),
                icon: const Icon(Icons.open_in_new),
                label: const Text('Open in browser'),
              ),
              OutlinedButton.icon(
                onPressed: () => openGuide(_url, download: true),
                icon: const Icon(Icons.download),
                label: const Text('Download PDF'),
              ),
              TextButton.icon(
                onPressed: () => setState(() {
                  _attempt++;
                  _available = _check();
                }),
                icon: const Icon(Icons.refresh),
                label: const Text('Retry'),
              ),
            ],
          ),
        ),
        Expanded(
          child: FutureBuilder<bool>(
            future: _available,
            builder: (context, result) {
              if (!result.hasData) {
                return const Center(child: CircularProgressIndicator());
              }
              if (result.data != true) {
                return const Center(
                  child: Text('Guide unavailable. Retry or open in browser.'),
                );
              }
              return KeyedSubtree(
                key: ValueKey(_attempt),
                child: guideViewer(_url),
              );
            },
          ),
        ),
        const Padding(
          padding: EdgeInsets.all(8),
          child: Text(
            'If the PDF does not appear, use Open in browser. Use Back to return to Budgee.',
          ),
        ),
      ],
    ),
  );
}
