import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:supabase_flutter/supabase_flutter.dart';

import 'app.dart';
import 'core/config.dart';
import 'core/secure_session_storage.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  var configured = AppConfig.ready;
  if (configured) {
    try {
      await Supabase.initialize(
        url: AppConfig.supabaseUrl,
        publishableKey: AppConfig.publishableKey,
        authOptions: FlutterAuthClientOptions(
          localStorage: SecureSessionStorage(
            Uri.parse(AppConfig.supabaseUrl).host,
          ),
          detectSessionInUri: false,
        ),
      );
    } catch (_) {
      configured = false;
    }
  }
  runApp(ProviderScope(child: BudgeeApp(configured: configured)));
}
