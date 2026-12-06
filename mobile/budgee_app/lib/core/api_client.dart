import 'dart:convert';

import 'package:http/http.dart' as http;

import 'request_keys.dart';

class ApiFailure implements Exception {
  const ApiFailure(this.message, {this.status = 0, this.code});
  final String message;
  final int status;

  /// The API's error code, such as `MFA_REQUIRED`, when it sent one.
  final String? code;
}

class ApiClient {
  ApiClient(
    this.baseUrl,
    this.token, {
    http.Client? client,
    RequestKeys? requestKeys,
    this.isCurrent,
    this.onUnauthorized,
    this.onSessionExpired,
    this.onSecondFactorRequired,
    this.unlockToken,
    this.onPinRequired,
  }) : _client = client ?? http.Client(),
       _requestKeys = requestKeys ?? MemoryRequestKeys();
  final String baseUrl;
  final Future<String?> Function() token;
  final http.Client _client;
  final RequestKeys _requestKeys;
  final bool Function()? isCurrent;
  final Future<void> Function()? onUnauthorized;

  /// The 15-day sign-in limit passed or the sign-in was revoked.
  final Future<void> Function(String message)? onSessionExpired;

  /// This sign-in has not passed its second factor (email code) yet.
  final void Function()? onSecondFactorRequired;

  /// The in-memory token from the last PIN unlock or email code, if any.
  final String? Function()? unlockToken;

  /// The app must be unlocked with the PIN again.
  final void Function()? onPinRequired;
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

  /// A POST that may take longer than usual, such as BG-57 AI commentary.
  Future<dynamic> slowWrite(
    String path,
    Map<String, dynamic> body,
    Duration timeout,
  ) => _send('POST', path, body, timeout);
  Future<dynamic> _send(
    String method,
    String path, [
    Map<String, dynamic>? body,
    Duration timeout = const Duration(seconds: 15),
  ]) async {
    try {
      return await _sendAuthenticated(method, path, body, timeout);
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
    Duration timeout,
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
    final unlock = unlockToken?.call();
    if (unlock != null) request.headers['X-Budgee-Unlock'] = unlock;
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
        await _client.send(request).timeout(timeout),
      ).timeout(timeout);
    } catch (_) {
      throw const ApiFailure(
        'Could not connect. Check your connection and retry.',
      );
    }
    _checkSession();
    final (code, serverMessage) = response.statusCode >= 300
        ? _error(response)
        : (null, null);
    if (response.statusCode == 401 && code == 'SESSION_EXPIRED') {
      final message = serverMessage ?? 'Please sign in again.';
      if (onSessionExpired != null) {
        await onSessionExpired!(message);
      } else {
        await onUnauthorized?.call();
      }
      throw ApiFailure(message, status: 401, code: code);
    }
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
    if (response.statusCode == 403 && code == 'MFA_REQUIRED') {
      onSecondFactorRequired?.call();
    }
    if (response.statusCode == 423 && code == 'PIN_REQUIRED') {
      onPinRequired?.call();
    }
    throw ApiFailure(
      serverMessage ?? 'Could not save or load this information. Try again.',
      status: response.statusCode,
      code: code,
    );
  }

  /// Reads only the API's structured error. Never shows arbitrary response text.
  static (String?, String?) _error(http.Response response) {
    try {
      final decoded = jsonDecode(response.body);
      if (decoded is Map && decoded['error'] is Map) {
        final error = decoded['error'] as Map;
        return (
          error['code'] is String ? error['code'] as String : null,
          error['message'] is String ? error['message'] as String : null,
        );
      }
    } catch (_) {
      /* Not an API error body. */
    }
    return (null, null);
  }

  void close() {
    _closed = true;
    _keyLoads.clear();
    _client.close();
  }
}
