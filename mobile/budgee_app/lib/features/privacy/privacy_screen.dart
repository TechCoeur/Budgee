import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/providers.dart';

// This version must match the server's accepted notice version.
const privacyNoticeVersion = '2026-12-04-draft-1';

class PrivacyScreen extends ConsumerStatefulWidget {
  const PrivacyScreen({
    this.requiredConsent = false,
    this.deletionPhase,
    super.key,
  });
  final bool requiredConsent;
  final String? deletionPhase;

  @override
  ConsumerState<PrivacyScreen> createState() => _PrivacyScreenState();
}

class _PrivacyScreenState extends ConsumerState<PrivacyScreen> {
  bool _busy = false;
  String? _message, _phase;

  Future<void> _accept() async {
    setState(() => _busy = true);
    try {
      await ref.read(apiProvider).write('/privacy/consent', {
        'noticeVersion': privacyNoticeVersion,
      });
      ref.invalidate(privacyConsentProvider);
      // The money plan may have been requested before the notice was accepted; load it again.
      if (mounted) refreshFinancials(ref);
      if (mounted) setState(() => _message = 'Privacy notice acknowledged.');
    } on ApiFailure catch (error) {
      if (mounted) setState(() => _message = error.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _export() async {
    setState(() => _busy = true);
    try {
      final data = await ref.read(apiProvider).get('/me/export');
      if (!mounted) return;
      // The data is shown only after a deliberate request; never copy it to
      // the clipboard or persist it in the app's unencrypted cache.
      await showDialog<void>(
        context: context,
        builder: (dialogContext) => AlertDialog(
          title: const Text('Your data in JSON format'),
          content: SizedBox(
            width: 600,
            height: 420,
            child: SingleChildScrollView(
              child: SelectableText(
                const JsonEncoder.withIndent('  ').convert(data),
              ),
            ),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(dialogContext),
              child: const Text('Close'),
            ),
          ],
        ),
      );
    } on ApiFailure catch (error) {
      if (mounted) setState(() => _message = error.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _refreshDeletion() async {
    try {
      final status =
          await ref.read(apiProvider).get('/me/deletion')
              as Map<String, dynamic>;
      if (mounted) setState(() => _phase = status['phase'] as String?);
    } on ApiFailure catch (error) {
      if (mounted) setState(() => _message = error.message);
    }
  }

  Future<void> _delete() async {
    final password = TextEditingController();
    final confirmation = TextEditingController();
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (dialogContext) => AlertDialog(
        title: const Text('Delete your Budgee account?'),
        content: SingleChildScrollView(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              const Text(
                'Your financial records and sign-in will be removed after the deletion job finishes. Backup copies may remain until their retention period expires. This cannot be undone.',
              ),
              const SizedBox(height: 16),
              TextField(
                controller: password,
                obscureText: true,
                decoration: const InputDecoration(
                  labelText: 'Password to verify your identity',
                ),
              ),
              TextField(
                controller: confirmation,
                autocorrect: false,
                decoration: const InputDecoration(
                  labelText: 'Type DELETE to confirm',
                ),
              ),
            ],
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(dialogContext, false),
            child: const Text('Cancel'),
          ),
          TextButton(
            onPressed: () => Navigator.pop(dialogContext, true),
            child: const Text('Request deletion'),
          ),
        ],
      ),
    );
    final secret = password.text;
    final typed = confirmation.text;
    password.dispose();
    confirmation.dispose();
    if (confirmed != true || !mounted) return;
    setState(() => _busy = true);
    try {
      final status = await ref.read(apiProvider).write('/me/deletion', {
        'password': secret,
        'confirmation': typed,
      }) as Map<String, dynamic>;
      if (mounted) {
        setState(() {
          _phase = status['phase'] as String?;
          _message = 'Deletion requested. Financial access is now blocked. Check status below.';
        });
      }
      if (mounted) ref.invalidate(deletionStatusProvider);
    } on ApiFailure catch (error) {
      if (mounted) setState(() => _message = error.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Privacy and account')),
    body: SafeArea(
      child: ListView(
        padding: const EdgeInsets.all(24),
        children: [
          Text(
            'Your information',
            style: Theme.of(context).textTheme.headlineSmall,
          ),
          const SizedBox(height: 12),
          const Text(
            'Budgee uses your email and the money details you enter to calculate your plan. It does not connect to your bank or move money. Financial records, accepted plans and corrections are stored with your account. Operational logs should contain request metadata, not your amounts or debt names.',
          ),
          const SizedBox(height: 12),
          const Text(
            'You can request a JSON export of your account. Confirmed deletion blocks further financial changes and removes active account data after the provider and database steps complete. Backup expiry and any required audit retention are subject to the published policy.',
          ),
          const SizedBox(height: 12),
          Text(
            'Notice version $privacyNoticeVersion',
            style: Theme.of(context).textTheme.bodySmall,
          ),
          if (_message != null)
            Padding(
              padding: const EdgeInsets.symmetric(vertical: 12),
              child: Text(_message!),
            ),
          if (widget.deletionPhase != null ||
              (_phase != null && _phase != 'active')) ...[
            Text('Deletion status: ${_phase ?? widget.deletionPhase}'),
            TextButton(
              onPressed: _refreshDeletion,
              child: const Text('Refresh deletion status'),
            ),
            TextButton(
              onPressed: () =>
                  ref.read(authenticationProvider.notifier).signOut(),
              child: const Text('Sign out'),
            ),
          ] else if (widget.requiredConsent) ...[
            const SizedBox(height: 12),
            FilledButton(
              onPressed: _busy ? null : _accept,
              child: const Text('Acknowledge and continue'),
            ),
            TextButton(
              onPressed: _busy
                  ? null
                  : () => ref.read(authenticationProvider.notifier).signOut(),
              child: const Text('Sign out'),
            ),
          ] else ...[
            const SizedBox(height: 20),
            OutlinedButton(
              onPressed: _busy ? null : _export,
              child: const Text('View my JSON export'),
            ),
            if (_phase != null && _phase != 'active') ...[
              Text('Deletion status: $_phase'),
              TextButton(
                onPressed: _refreshDeletion,
                child: const Text('Refresh deletion status'),
              ),
            ] else
              TextButton(
                onPressed: _busy ? null : _delete,
                child: const Text('Delete my account'),
              ),
          ],
        ],
      ),
    ),
  );
}
