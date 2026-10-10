import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'core/providers.dart';
import 'core/theme.dart';
import 'core/widgets.dart';
import 'features/authentication/login_screen.dart';
import 'features/dashboard/money_home.dart';
import 'features/onboarding/opening_balance_screen.dart';

class BudgeeApp extends ConsumerWidget {
  const BudgeeApp({required this.configured, super.key});
  final bool configured;
  @override
  Widget build(BuildContext context, WidgetRef ref) => MaterialApp(
    key: ValueKey(
      configured ? ref.watch(sessionProvider).value?.user.id : 'setup',
    ),
    title: 'Budgee',
    debugShowCheckedModeBanner: false,
    theme: budgeeTheme(),
    home: configured ? const AuthGate() : const GettingReady(),
  );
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
  Widget build(BuildContext context, WidgetRef ref) => ref
      .watch(sessionProvider)
      .when(
        loading: () =>
            const Scaffold(body: Center(child: CircularProgressIndicator())),
        error: (error, stack) => Scaffold(
          body: ErrorNotice(
            error,
            retry: () => ref.invalidate(sessionProvider),
          ),
        ),
        data: (session) =>
            session == null ? const LoginScreen() : const WalletGate(),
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
