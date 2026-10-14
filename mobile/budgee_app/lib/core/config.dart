import 'package:flutter/foundation.dart';

class AppConfig {
  static const apiUrl = String.fromEnvironment('API_BASE_URL');
  static const supabaseUrl = String.fromEnvironment('SUPABASE_URL');
  static const publishableKey = String.fromEnvironment(
    'SUPABASE_PUBLISHABLE_KEY',
  );
  static bool get ready {
    final api = Uri.tryParse(apiUrl);
    final auth = Uri.tryParse(supabaseUrl);
    final secureApi =
        api?.scheme == 'https' ||
        (kDebugMode &&
            api?.scheme == 'http' &&
            ['localhost', '127.0.0.1', '10.0.2.2'].contains(api?.host));
    return secureApi &&
        api!.host.isNotEmpty &&
        auth?.scheme == 'https' &&
        auth!.host.isNotEmpty &&
        publishableKey.startsWith('sb_publishable_');
  }
}
