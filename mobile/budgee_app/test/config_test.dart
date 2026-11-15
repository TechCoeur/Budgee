import 'package:budgee_app/core/config.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  group('API URL policy', () {
    test('release mode accepts HTTPS and rejects every HTTP origin', () {
      expect(
        AppConfig.allowsApiUrl('https://api.example.test', debugMode: false),
        isTrue,
      );
      for (final url in [
        'http://api.example.test',
        'http://localhost:5080',
        'http://127.0.0.1:5080',
        'http://10.0.2.2:5080',
        'not a URL',
      ]) {
        expect(
          AppConfig.allowsApiUrl(url, debugMode: false),
          isFalse,
          reason: url,
        );
      }
    });

    test('debug mode permits only the configured local HTTP hosts', () {
      for (final url in [
        'http://localhost:5080',
        'http://127.0.0.1:5080',
        'http://10.0.2.2:5080',
      ]) {
        expect(
          AppConfig.allowsApiUrl(url, debugMode: true),
          isTrue,
          reason: url,
        );
      }
      expect(
        AppConfig.allowsApiUrl('http://api.example.test', debugMode: true),
        isFalse,
      );
    });
  });
}
