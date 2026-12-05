import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'core/providers.dart';
import 'core/api_client.dart';
import 'core/theme.dart';
import 'core/widgets.dart';
import 'features/authentication/email_code_screen.dart';
import 'features/authentication/login_screen.dart';
import 'features/authentication/recovery_screen.dart';
import 'features/dashboard/money_home.dart';
import 'features/onboarding/opening_balance_screen.dart';
import 'features/privacy/privacy_screen.dart';

class BudgeeApp extends ConsumerWidget {
  const BudgeeApp({required this.configured, super.key});
  final bool configured;
  @override
  Widget build(BuildContext context, WidgetRef ref) => MaterialApp(
    key: ValueKey(
      configured ? ref.watch(authenticationProvider).epoch : 'setup',
    ),
    title: 'Budgee',
    debugShowCheckedModeBanner: false,
    theme: budgeeTheme(),
    builder: (context, child) => ResponsiveFrame(child: child!),
    home: configured ? const AuthGate() : const GettingReady(),
  );
}

/// On wide browser windows, keeps Budgee to a centred phone-to-tablet
/// width column instead of stretching every line edge to edge.
class ResponsiveFrame extends StatelessWidget {
  const ResponsiveFrame({required this.child, super.key});
  final Widget child;
  @override
  Widget build(BuildContext context) {
    final width = MediaQuery.sizeOf(context).width;
    if (width <= contentMaxWidth) return child;
    return ColoredBox(
      color: const Color(0xFFF3EFE6),
      child: Center(
        child: DecoratedBox(
          decoration: const BoxDecoration(
            boxShadow: [BoxShadow(color: Color(0x14000000), blurRadius: 24)],
          ),
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: contentMaxWidth),
            child: MediaQuery(
              data: MediaQuery.of(context).copyWith(
                size: Size(contentMaxWidth, MediaQuery.sizeOf(context).height),
              ),
              child: child,
            ),
          ),
        ),
      ),
    );
  }
}

class GettingReady extends StatelessWidget {
  const GettingReady({super.key});
  @override
  Widget build(BuildContext context) => Scaffold(
    body: SafeArea(
      child: Center(
        child: Padding(
          padding: const EdgeInsets.all(28),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Image.asset('assets/brand/budgee-full.png', width: 300),
              const SizedBox(height: 24),
              Text(
                'Make room for what matters.',
                style: Theme.of(context).textTheme.headlineSmall,
                textAlign: TextAlign.center,
              ),
              const SizedBox(height: 16),
              const Text(
                'Budgee is getting ready. Your money plan will be available once setup is complete.',
                textAlign: TextAlign.center,
              ),
            ],
          ),
        ),
      ),
    ),
  );
}

class AuthGate extends ConsumerWidget {
  const AuthGate({super.key});
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final auth = ref.watch(authenticationProvider);
    if (auth.initializing) {
      return const Scaffold(body: Center(child: CircularProgressIndicator()));
    }
    if (auth.storageFailed) {
      return Scaffold(
        body: ErrorNotice(
          const ApiFailure(
            'Could not access secure sign-in storage. Restart Budgee and try again.',
          ),
          retry: () => ref.invalidate(authenticationProvider),
        ),
      );
    }
    if (auth.recovering) return const RecoveryScreen();
    return auth.session == null ? const LoginScreen() : const SecurityGate();
  }
}

/// Every sign-in passes an emailed code before any money screen loads.
class SecurityGate extends ConsumerWidget {
  const SecurityGate({super.key});
  @override
  Widget build(BuildContext context, WidgetRef ref) => ref
      .watch(securityStatusProvider)
      .when(
        // Keep the code screen (and its typed code) while re-checking.
        skipLoadingOnRefresh: false,
        loading: () =>
            const Scaffold(body: Center(child: CircularProgressIndicator())),
        error: (error, stack) => Scaffold(
          body: ErrorNotice(
            error,
            retry: () => ref.invalidate(securityStatusProvider),
          ),
        ),
        data: (status) => status['verified'] == true
            ? const PrivacyGate()
            : EmailCodeScreen(email: status['email'] as String?),
      );
}

class PrivacyGate extends ConsumerWidget {
  const PrivacyGate({super.key});
  @override
  Widget build(BuildContext context, WidgetRef ref) => ref
      .watch(deletionStatusProvider)
      .when(
        loading: () =>
            const Scaffold(body: Center(child: CircularProgressIndicator())),
        error: (error, stack) => Scaffold(
          body: ErrorNotice(
            error,
            retry: () => ref.invalidate(deletionStatusProvider),
          ),
        ),
        data: (phase) => phase != 'active'
            ? PrivacyScreen(deletionPhase: phase)
            : ref
                  .watch(privacyConsentProvider)
                  .when(
                    loading: () => const Scaffold(
                      body: Center(child: CircularProgressIndicator()),
                    ),
                    error: (error, stack) => Scaffold(
                      body: ErrorNotice(
                        error,
                        retry: () => ref.invalidate(privacyConsentProvider),
                      ),
                    ),
                    data: (consent) =>
                        consent?['noticeVersion'] == privacyNoticeVersion
                        ? const WalletGate()
                        : const PrivacyScreen(requiredConsent: true),
                  ),
      );
}

class WalletGate extends ConsumerWidget {
  const WalletGate({super.key});
  @override
  Widget build(BuildContext context, WidgetRef ref) => ref
      .watch(walletProvider)
      .when(
        loading: () =>
            const Scaffold(body: Center(child: CircularProgressIndicator())),
        error: (error, stack) => Scaffold(
          body: ErrorNotice(error, retry: () => ref.invalidate(walletProvider)),
        ),
        data: (wallet) =>
            wallet == null ? const OpeningBalanceScreen() : const MoneyHome(),
      );
}
