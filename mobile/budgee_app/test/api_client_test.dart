import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:budgee_app/core/api_client.dart';

void main() {
  test('retries reuse idempotency key and successes clear it', () async {
    final keys = <String>[];
    final client = ApiClient(
      'https://example.test',
      () async => 'test-token',
      client: MockClient((request) async {
        expect(request.headers['Authorization'], 'Bearer test-token');
        keys.add(request.headers['Idempotency-Key']!);
        if (keys.length == 1) {
          throw const SocketException('simulated network loss');
        }
        return http.Response('{"id":"created"}', 200);
      }),
    );
    await expectLater(
      client.write('/me', {'availableMinor': 1}),
      throwsA(isA<ApiFailure>()),
    );
    await client.write('/me', {'availableMinor': 1});
    await client.write('/me', {'availableMinor': 1});
    expect(keys[0], keys[1]);
    expect(keys[1], isNot(keys[2]));
    client.close();
  });
  test('missing authentication prevents a network request', () async {
    var sent = false;
    final client = ApiClient(
      'https://example.test',
      () async => null,
      client: MockClient((_) async {
        sent = true;
        return http.Response('{}', 200);
      }),
    );
    await expectLater(client.get('/me'), throwsA(isA<ApiFailure>()));
    expect(sent, false);
    client.close();
  });
  test('raw server errors are never displayed', () async {
    final client = ApiClient(
      'https://example.test',
      () async => 'test-token',
      client: MockClient(
        (_) async => http.Response('password=DO_NOT_DISPLAY', 500),
      ),
    );
    try {
      await client.get('/me');
      fail('Expected failure');
    } on ApiFailure catch (e) {
      expect(e.message, isNot(contains('DO_NOT_DISPLAY')));
    }
    client.close();
  });
}
