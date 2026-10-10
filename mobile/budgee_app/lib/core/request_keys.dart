import 'dart:convert';

import 'package:crypto/crypto.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:uuid/uuid.dart';

abstract interface class RequestKeys {
  Future<String> getOrCreate(String intent);
  Future<void> remove(String intent);
}

class MemoryRequestKeys implements RequestKeys {
  final _keys = <String, String>{};
  @override
  Future<String> getOrCreate(String intent) async =>
      _keys.putIfAbsent(intent, () => const Uuid().v4());
  @override
  Future<void> remove(String intent) async {
    _keys.remove(intent);
  }
}

class SecureRequestKeys implements RequestKeys {
  SecureRequestKeys(this.namespace);
  final String namespace;
  static const _storage = FlutterSecureStorage();
  String _key(String intent) =>
      'budgee.requests.$namespace.${sha256.convert(utf8.encode(intent))}';
  @override
  Future<String> getOrCreate(String intent) async {
    final key = _key(intent);
    final existing = await _storage.read(key: key);
    if (existing != null) return existing;
    final id = const Uuid().v4();
    await _storage.write(key: key, value: id);
    return id;
  }

  @override
  Future<void> remove(String intent) => _storage.delete(key: _key(intent));
}
