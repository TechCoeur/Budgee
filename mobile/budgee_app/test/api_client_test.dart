import 'dart:io';
import 'dart:async';

import 'package:budgee_app/core/request_keys.dart';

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
  test('a rejected write signs out once and is never replayed', () async {
    var requests = 0, rejected = 0;
    final client = ApiClient(
      'https://example.test',
      () async => 'expired',
      onUnauthorized: () async {
        rejected++;
      },
      client: MockClient((_) async {
        requests++;
        return http.Response('{"error":{"message":"DO_NOT_DISPLAY"}}', 401);
      }),
    );
    await expectLater(
      client.write('/obligations/id/confirm', {'amountMinor': 100}),
      throwsA(
        isA<ApiFailure>()
            .having((e) => e.status, 'status', 401)
            .having(
              (e) => e.message,
              'safe message',
              isNot(contains('DO_NOT_DISPLAY')),
            ),
      ),
    );
    expect(requests, 1);
    expect(rejected, 1);
    client.close();
  });
  test(
    'account changes while loading a key prevent the financial write',
    () async {
      final keys = DelayedKeys();
      var current = true, requests = 0;
      final client = ApiClient(
        'https://example.test',
        () async => 'alice',
        isCurrent: () => current,
        requestKeys: keys,
        client: MockClient((_) async {
          requests++;
          return http.Response('{}', 200);
        }),
      );
      final write = client.write('/me', {'availableMinor': 100});
      final failed = expectLater(write, throwsA(isA<ApiFailure>()));
      await keys.started.future;
      current = false;
      keys.result.complete('dedupe-key');
      await failed;
      expect(requests, 0);
      client.close();
    },
  );
  test('a late response from a previous account is discarded', () async {
    final response = Completer<http.Response>(), sent = Completer<void>();
    var current = true, rejected = 0;
    final client = ApiClient(
      'https://example.test',
      () async => 'alice',
      isCurrent: () => current,
      onUnauthorized: () async {
        rejected++;
      },
      client: MockClient((_) {
        sent.complete();
        return response.future;
      }),
    );
    final read = client.get('/me');
    final failed = expectLater(read, throwsA(isA<ApiFailure>()));
    await sent.future;
    current = false;
    response.complete(http.Response('{"name":"Alice private wallet"}', 200));
    await failed;
    expect(rejected, 0);
    client.close();
  });
  test('closed clients cannot send requests', () async {
    var sent = false;
    final client = ApiClient(
      'https://example.test',
      () async => 'alice',
      client: MockClient((_) async {
        sent = true;
        return http.Response('{}', 200);
      }),
    );
    client.close();
    await expectLater(client.get('/me'), throwsA(isA<ApiFailure>()));
    expect(sent, false);
  });
}

class DelayedKeys implements RequestKeys {
  final started = Completer<void>();
  final result = Completer<String>();
  @override
  Future<String> getOrCreate(String intent) {
    started.complete();
    return result.future;
  }

  @override
  Future<void> remove(String intent) async {}
}
