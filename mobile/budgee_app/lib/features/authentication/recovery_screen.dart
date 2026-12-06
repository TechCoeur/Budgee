import 'package:flutter/material.dart';

import '../../core/branding.dart';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:supabase_flutter/supabase_flutter.dart';

import '../../core/authentication.dart';
import 'auth_messages.dart';
import 'password_field.dart';

class RecoveryScreen extends ConsumerStatefulWidget {
  const RecoveryScreen({super.key});
  @override
  ConsumerState<RecoveryScreen> createState() => _RecoveryState();
}

class _RecoveryState extends ConsumerState<RecoveryScreen> {
  final _form = GlobalKey<FormState>();
  final _password = TextEditingController(),
      _confirmation = TextEditingController();
  bool _busy = false;
  String? _error;
  @override
  void dispose() {
    _password.dispose();
    _confirmation.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!_form.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref
          .read(authenticationProvider.notifier)
          .updatePassword(_password.text);
    } catch (error) {
      if (mounted) {
        setState(
          () => _error = authFailureMessage(error, AuthAction.updatePassword),
        );
      }
    } finally {
      if (mounted) setState(() => _busy = false);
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
                  const BudgeeBrand(showTagline: true),
                  const SizedBox(height: 24),
                  Text(
                    'Choose a new password',
                    style: Theme.of(context).textTheme.headlineSmall,
                  ),
                  const SizedBox(height: 24),
                  PasswordField(
                    controller: _password,
                    enabled: !_busy,
                    label: 'New password',
                    autofillHints: const [AutofillHints.newPassword],
                    helperText: passwordPolicy,
                    validator: (v) => (v?.length ?? 0) >= 12
                        ? null
                        : 'Use at least 12 characters.',
                  ),
                  const SizedBox(height: 16),
                  PasswordField(
                    controller: _confirmation,
                    enabled: !_busy,
                    label: 'Confirm new password',
                    autofillHints: const [AutofillHints.newPassword],
                    validator: (v) =>
                        v == _password.text ? null : 'Passwords must match.',
                  ),
                  if (_error != null)
                    Padding(
                      padding: const EdgeInsets.only(top: 16),
                      child: Semantics(liveRegion: true, child: Text(_error!)),
                    ),
                  const SizedBox(height: 24),
                  SizedBox(
                    width: double.infinity,
                    child: FilledButton(
                      onPressed: _busy ? null : _submit,
                      child: Text(_busy ? 'Please wait…' : 'Update password'),
                    ),
                  ),
                  TextButton(
                    onPressed: _busy
                        ? null
                        : () => ref
                              .read(authenticationProvider.notifier)
                              .signOut(),
                    child: const Text('Back to sign in'),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    ),
  );
}

/// BG-60: shown when a recovery email link opens Budgee. The one-time token
/// is only sent after the tap, so email link scanners cannot use it up.
class RecoveryLinkScreen extends ConsumerStatefulWidget {
  const RecoveryLinkScreen({super.key});
  @override
  ConsumerState<RecoveryLinkScreen> createState() => _RecoveryLinkState();
}

class _RecoveryLinkState extends ConsumerState<RecoveryLinkScreen> {
  bool _busy = false;
  String? _error;

  Future<void> _continue() async {
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(authenticationProvider.notifier).openRecoveryLink();
    } on AuthRetryableFetchException catch (error) {
      if (mounted && error.statusCode == null) {
        setState(
          () => _error = 'Could not reach the sign-in service. Check your connection and tap Continue again.',
        );
      }
    } catch (_) {
      // The link was rejected; sign in shows what to do next.
    } finally {
      if (mounted) setState(() => _busy = false);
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
            child: Column(
              children: [
                const BudgeeBrand(showTagline: true),
                const SizedBox(height: 24),
                Text(
                  'Reset your password',
                  style: Theme.of(context).textTheme.headlineSmall,
                ),
                const SizedBox(height: 16),
                const Text(
                  'Tap Continue to check your recovery link and choose a new password.',
                  textAlign: TextAlign.center,
                ),
                if (_error != null)
                  Padding(
                    padding: const EdgeInsets.only(top: 16),
                    child: Semantics(liveRegion: true, child: Text(_error!)),
                  ),
                const SizedBox(height: 24),
                SizedBox(
                  width: double.infinity,
                  child: FilledButton(
                    onPressed: _busy ? null : _continue,
                    child: Text(_busy ? 'Checking…' : 'Continue'),
                  ),
                ),
                TextButton(
                  onPressed: _busy
                      ? null
                      : () => ref
                            .read(authenticationProvider.notifier)
                            .cancelRecoveryLink(),
                  child: const Text('Back to sign in'),
                ),
              ],
            ),
          ),
        ),
      ),
    ),
  );
}
