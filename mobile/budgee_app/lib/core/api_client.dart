import 'dart:convert';

import 'package:http/http.dart' as http;

import 'request_keys.dart';

class ApiFailure implements Exception {
  const ApiFailure(this.message, {this.status = 0});
  final String message;
  final int status;
}

class ApiClient {
  ApiClient(
    this.baseUrl,
    this.token, {
    http.Client? client,
    RequestKeys? requestKeys,
    this.isCurrent,
    this.onUnauthorized,
  }) : _client = client ?? http.Client(),
       _requestKeys = requestKeys ?? MemoryRequestKeys();
  final String baseUrl;
  final Future<String?> Function() token;
  final http.Client _client;
  final RequestKeys _requestKeys;
  final bool Function()? isCurrent;
  final Future<void> Function()? onUnauthorized;
  bool _closed = false;
  void _checkSession() {
    if (_closed || !(isCurrent?.call() ?? true)) {
      throw const ApiFailure('Please sign in again.', status: 401);
    }
  }

  final _keyLoads = <String, Future<String>>{};

  Future<dynamic> get(String path) => _send('GET', path);
  Future<dynamic> write(
    String path,
    Map<String, dynamic> body, {
    String method = 'POST',
  }) => _send(method, path, body);
  Future<dynamic> _send(
    String method,
    String path, [
    Map<String, dynamic>? body,
  ]) async {
    try {
      return await _sendAuthenticated(method, path, body);
    } on ApiFailure {
      rethrow;
    } catch (_) {
      throw const ApiFailure('Could not complete this safely. Try again.');
    }
  }

  Future<dynamic> _sendAuthenticated(
    String method,
    String path,
    Map<String, dynamic>? body,
  ) async {
    _checkSession();
    final accessToken = await token();
    _checkSession();
    if (accessToken == null) {
      throw const ApiFailure('Please sign in again.', status: 401);
    }
    final encoded = body == null ? '' : jsonEncode(body);
    final intent = '$method $path $encoded';
    final request = http.Request(
      method,
      Uri.parse('${baseUrl.replaceFirst(RegExp(r'/+$'), '')}/api/v1$path'),
    );
    request.headers['Authorization'] = 'Bearer $accessToken';
    if (body != null) {
      request.headers['Content-Type'] = 'application/json';
      // Preserve the same key after a timeout/error so a retry cannot duplicate the write.
      request.headers['Idempotency-Key'] = await _keyLoads.putIfAbsent(
        intent,
        () => _requestKeys.getOrCreate(intent),
      );
      request.body = encoded;
    }
    _checkSession();
    http.Response response;
    try {
      response = await http.Response.fromStream(
        await _client.send(request).timeout(const Duration(seconds: 15)),
      ).timeout(const Duration(seconds: 15));
    } catch (_) {
      throw const ApiFailure(
        'Could not connect. Check your connection and retry.',
      );
    }
    _checkSession();
    if (response.statusCode == 401) {
      await onUnauthorized?.call();
      throw const ApiFailure(
        'Your session ended. Please sign in again.',
        status: 401,
      );
    }
    if (response.statusCode >= 200 && response.statusCode < 300) {
      final result = response.body.isEmpty ? null : jsonDecode(response.body);
      try {
        await _requestKeys.remove(intent);
        _keyLoads.remove(intent);
      } catch (_) {
        /* Retain the key if secure cleanup fails; duplicate safety takes priority. */
      }
      _checkSession();
      return result;
    }
    var message = response.statusCode == 401
        ? 'Please sign in again.'
        : 'Could not save or load this information. Try again.';
    try {
      final decoded = jsonDecode(response.body);
      if (decoded is Map && decoded['error'] is Map) {
        message = decoded['error']['message'] as String;
      }
    } catch (_) {
      /* Do not expose arbitrary server response text. */
    }
    throw ApiFailure(message, status: response.statusCode);
  }

  void close() {
    _closed = true;
    _keyLoads.clear();
    _client.close();
  }
}
