import 'dart:async';

import 'package:flutter/material.dart';

import '../../core/branding.dart';

import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/providers.dart';

/// Second sign-in step: a 6-digit code emailed to the account's address.
/// Every new sign-in needs it, and the sign-in then lasts at most 15 days.
class EmailCodeScreen extends ConsumerStatefulWidget {
  const EmailCodeScreen({super.key, this.email, this.sendOnOpen = true});

  /// The masked address from the API, such as `j***@example.com`.
  final String? email;
  final bool sendOnOpen;
  @override
  ConsumerState<EmailCodeScreen> createState() => _EmailCodeScreenState();
}

class _EmailCodeScreenState extends ConsumerState<EmailCodeScreen> {
  final _code = TextEditingController();
  bool _sending = false, _verifying = false, _sent = false;
  String? _notice;
  String? _sentTo;
  int _wait = 0;
  Timer? _timer;

  @override
  void initState() {
    super.initState();
    if (widget.sendOnOpen) {
      WidgetsBinding.instance.addPostFrameCallback((_) => _send());
    }
  }

  @override
  void dispose() {
    _timer?.cancel();
    _code.dispose();
    super.dispose();
  }

  void _countdown(int seconds) {
    _timer?.cancel();
    setState(() => _wait = seconds);
    _timer = Timer.periodic(const Duration(seconds: 1), (timer) {
      if (!mounted) return timer.cancel();
      setState(() => _wait = _wait > 0 ? _wait - 1 : 0);
      if (_wait == 0) timer.cancel();
    });
  }

  Future<void> _send() async {
    if (_sending || !mounted) return;
    setState(() {
      _sending = true;
      _notice = null;
    });
    try {
      final result =
          await ref.read(apiProvider).write('/security/mfa/email/send', {})
              as Map<String, dynamic>;
      if (!mounted) return;
      setState(() {
        _sent = true;
        _sentTo = result['sentTo'] as String?;
      });
      _countdown((result['resendAfterSeconds'] as num?)?.toInt() ?? 60);
    } on ApiFailure catch (error) {
      if (!mounted) return;
      setState(() => _notice = error.message);
      if (error.code == 'CODE_RESEND_WAIT') {
        // A code was sent moments ago (for example before a reload); it still works.
        setState(() => _sent = true);
        final seconds = RegExp(r'\d+').firstMatch(error.message)?.group(0);
        _countdown(int.tryParse(seconds ?? '') ?? 60);
      }
    } finally {
      if (mounted) setState(() => _sending = false);
    }
  }

  Future<void> _verify() async {
    final code = _code.text.trim();
    if (!RegExp(r'^\d{6}$').hasMatch(code)) {
      setState(() => _notice = 'Enter the 6-digit code from the email.');
      return;
    }
    setState(() {
      _verifying = true;
      _notice = null;
    });
    try {
      final result = await ref.read(apiProvider).write(
        '/security/mfa/email/verify',
        {'code': code},
      ) as Map<String, dynamic>?;
      if (!mounted) return;
      final token = result?['unlockToken'];
      if (token is String) ref.read(unlockTokenProvider.notifier).set(token);
      ref.invalidate(securityStatusProvider);
    } on ApiFailure catch (error) {
      if (mounted) {
        setState(() => _notice = error.message);
        if (error.code == 'CODE_EXPIRED') _code.clear();
      }
    } finally {
      if (mounted) setState(() => _verifying = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final busy = _sending || _verifying;
    final to = _sentTo ?? widget.email ?? 'your email';
    return Scaffold(
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(28),
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 440),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  const BudgeeBrand(),
                  const SizedBox(height: 16),
                  Text(
                    'Check your email',
                    style: Theme.of(context).textTheme.headlineSmall,
                    textAlign: TextAlign.center,
                  ),
                  const SizedBox(height: 12),
                  Text(
                    _sent
                        ? 'We sent a 6-digit code to $to. It expires in 10 minutes.'
                        : 'We will send a 6-digit code to $to.',
                    textAlign: TextAlign.center,
                  ),
                  const SizedBox(height: 4),
                  Text(
                    'Not in your inbox? Check Spam or All Mail.',
                    style: Theme.of(context).textTheme.bodySmall,
                    textAlign: TextAlign.center,
                  ),
                  const SizedBox(height: 24),
                  TextField(
                    key: const Key('email-code'),
                    controller: _code,
                    enabled: !_verifying,
                    autofocus: true,
                    keyboardType: TextInputType.number,
                    textInputAction: TextInputAction.done,
                    autofillHints: const [AutofillHints.oneTimeCode],
                    inputFormatters: [
                      FilteringTextInputFormatter.digitsOnly,
                      LengthLimitingTextInputFormatter(6),
                    ],
                    textAlign: TextAlign.center,
                    style: Theme.of(context).textTheme.headlineSmall
                        ?.copyWith(letterSpacing: 8),
                    decoration: const InputDecoration(labelText: 'Code'),
                    onSubmitted: (_) => busy ? null : _verify(),
                  ),
                  if (_notice != null)
                    Padding(
                      padding: const EdgeInsets.only(top: 16),
                      child: Semantics(
                        liveRegion: true,
                        child: Text(_notice!, textAlign: TextAlign.center),
                      ),
                    ),
                  const SizedBox(height: 24),
                  FilledButton(
                    onPressed: busy ? null : _verify,
                    child: Text(_verifying ? 'Checking…' : 'Continue'),
                  ),
                  TextButton(
                    onPressed: busy || _wait > 0 ? null : _send,
                    child: Text(
                      _sending
                          ? 'Sending…'
                          : _wait > 0
                          ? 'Send a new code in ${_wait}s'
                          : _sent
                          ? 'Send a new code'
                          : 'Send code',
                    ),
                  ),
                  TextButton(
                    onPressed: busy
                        ? null
                        : () => ref
                              .read(authenticationProvider.notifier)
                              .signOut(),
                    child: const Text('Use a different account'),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}
