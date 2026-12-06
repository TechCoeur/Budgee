import 'package:flutter/material.dart';

import '../../core/branding.dart';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/authentication.dart';
import '../install/install_context.dart';
import '../install/install_guide.dart';
import '../help/user_guide_screen.dart';
import 'auth_messages.dart';
import 'password_field.dart';

class LoginScreen extends ConsumerStatefulWidget {
  const LoginScreen({super.key});
  @override
  ConsumerState<LoginScreen> createState() => _LoginState();
}

class _LoginState extends ConsumerState<LoginScreen> {
  final _form = GlobalKey<FormState>();
  final _email = TextEditingController(), _password = TextEditingController();
  bool _busy = false;
  String? _notice;
  @override
  void dispose() {
    _email.dispose();
    _password.dispose();
    super.dispose();
  }

  Future<void> _submit(bool register) async {
    if (!_form.currentState!.validate()) return;
    if (register && _password.text.length < 12) {
      setState(
        () => _notice = 'Use at least 12 characters for a new password.',
      );
      return;
    }
    setState(() {
      _busy = true;
      _notice = null;
    });
    try {
      final auth = ref.read(authenticationProvider.notifier);
      if (register) {
        await auth.register(_email.text.trim(), _password.text);
        if (mounted) {
          setState(
            () => _notice =
                'Check your email to confirm your account, then sign in.',
          );
        }
        if (mounted) _password.clear();
      } else {
        await auth.signIn(_email.text.trim(), _password.text);
      }
    } catch (error) {
      if (mounted) {
        setState(
          () => _notice = authFailureMessage(
            error,
            register ? AuthAction.register : AuthAction.signIn,
          ),
        );
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _reset() async {
    if (!_email.text.trim().contains('@')) {
      setState(() => _notice = 'Enter your email to request a recovery link.');
      return;
    }
    setState(() {
      _busy = true;
      _notice = null;
    });
    String notice = Authentication.resetNotice;
    try {
      await ref
          .read(authenticationProvider.notifier)
          .requestReset(_email.text.trim());
    } on ResetUnreachable {
      notice = Authentication.resetUnreachable;
    }
    if (mounted) {
      _password.clear();
      setState(() {
        _busy = false;
        _notice = notice;
      });
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    body: SafeArea(
      child: Center(
        child: SingleChildScrollView(
          padding: const EdgeInsets.all(28),
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 440),
            child: Form(
              key: _form,
              child: Column(
                children: [
                  const BudgeeBrand(),
                  const SizedBox(height: 24),
                  Text(
                    budgeeTagline,
                    style: Theme.of(context).textTheme.headlineSmall,
                    textAlign: TextAlign.center,
                  ),
                  const SizedBox(height: 24),
                  TextFormField(
                    controller: _email,
                    enabled: !_busy,
                    keyboardType: TextInputType.emailAddress,
                    autofillHints: const [AutofillHints.email],
                    decoration: const InputDecoration(labelText: 'Email'),
                    validator: (v) => v != null && v.contains('@')
                        ? null
                        : 'Enter your email.',
                  ),
                  const SizedBox(height: 16),
                  PasswordField(
                    controller: _password,
                    enabled: !_busy,
                    label: 'Password',
                    autofillHints: const [AutofillHints.password],
                    helperText: 'New accounts: $passwordPolicy',
                    validator: (v) => (v?.isNotEmpty ?? false)
                        ? null
                        : 'Enter your password.',
                  ),
                  if ((_notice ?? ref.watch(authenticationProvider).notice) !=
                      null)
                    Padding(
                      padding: const EdgeInsets.only(top: 16),
                      child: Semantics(
                        liveRegion: true,
                        child: Text(
                          _notice ?? ref.watch(authenticationProvider).notice!,
                        ),
                      ),
                    ),
                  const SizedBox(height: 24),
                  SizedBox(
                    width: double.infinity,
                    child: FilledButton(
                      onPressed: _busy ? null : () => _submit(false),
                      child: Text(_busy ? 'Please wait…' : 'Sign in'),
                    ),
                  ),
                  TextButton(
                    onPressed: _busy ? null : () => _submit(true),
                    child: const Text('Create an account'),
                  ),
                  TextButton(
                    onPressed: _busy ? null : _reset,
                    child: const Text('Forgot password?'),
                  ),
                  TextButton.icon(
                    onPressed: () => Navigator.push(
                      context,
                      MaterialPageRoute<void>(
                        builder: (_) => const UserGuideScreen(),
                      ),
                    ),
                    icon: const Icon(Icons.help_outline),
                    label: const Text('User Guide'),
                  ),
                  // Contextual install guidance (BG-50, BG-59): none once
                  // installed, Home Screen steps in a phone browser, and the
                  // QR code for another device only on desktop.
                  switch (ref.watch(installContextProvider)) {
                    InstallContext.installed => const SizedBox.shrink(),
                    InstallContext.mobileBrowser => TextButton.icon(
                      onPressed: () => showHomeScreenGuide(context),
                      icon: const Icon(Icons.add_to_home_screen_outlined),
                      label: const Text('Add Budgee to your Home Screen'),
                    ),
                    InstallContext.desktopBrowser => TextButton.icon(
                      onPressed: () => showInstallGuide(context),
                      icon: const Icon(Icons.qr_code_2_outlined),
                      label: const Text('Use Budgee on your phone'),
                    ),
                  },
                  const SizedBox(height: 24),
                  const TechCoeurSignature(),
                ],
              ),
            ),
          ),
        ),
      ),
    ),
  );
}
