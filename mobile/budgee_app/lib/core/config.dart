import 'package:flutter/foundation.dart';

class AppConfig {
  static const apiUrl = String.fromEnvironment('API_BASE_URL');
  static const supabaseUrl = String.fromEnvironment('SUPABASE_URL');
  static const publishableKey = String.fromEnvironment(
    'SUPABASE_PUBLISHABLE_KEY',
  );

  static bool allowsApiUrl(String value, {required bool debugMode}) {
    final api = Uri.tryParse(value);
    if (api == null || api.host.isEmpty) return false;
    if (api.scheme == 'https') return true;
    return debugMode &&
        api.scheme == 'http' &&
        ['localhost', '127.0.0.1', '10.0.2.2'].contains(api.host);
  }

  static bool get ready {
    final auth = Uri.tryParse(supabaseUrl);
    return allowsApiUrl(apiUrl, debugMode: kDebugMode) &&
        auth?.scheme == 'https' &&
        auth!.host.isNotEmpty &&
        publishableKey.startsWith('sb_publishable_');
  }
}
