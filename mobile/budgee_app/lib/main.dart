import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:supabase_flutter/supabase_flutter.dart';

import 'app.dart';
import 'core/config.dart';
import 'core/branding.dart';
import 'core/authentication.dart';
import 'core/providers.dart';
import 'core/secure_session_storage.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  registerBrandFontLicenses();
  var configured = AppConfig.ready;
  if (configured) {
    try {
      await Supabase.initialize(
        url: AppConfig.supabaseUrl,
        publishableKey: AppConfig.publishableKey,
        debug: false,
        authOptions: FlutterAuthClientOptions(
          localStorage: SecureSessionStorage(
            Uri.parse(AppConfig.supabaseUrl).host,
          ),
          authFlowType: AuthFlowType.pkce,
          pkceAsyncStorage: SecurePkceStorage(
            Uri.parse(AppConfig.supabaseUrl).host,
          ),
          detectSessionInUriPredicate: isAuthCallback,
        ),
      );
    } catch (_) {
      configured = false;
    }
  }
  runApp(
    ProviderScope(
      retry: budgeeRetry,
      child: BudgeeApp(configured: configured),
    ),
  );
}
