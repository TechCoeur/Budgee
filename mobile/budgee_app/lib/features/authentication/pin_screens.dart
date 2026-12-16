import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/providers.dart';
import '../../core/widgets.dart';

/// Same rule as the API: 6 digits, not all the same, not a straight run.
String? pinProblem(String pin) {
  if (!RegExp(r'^\d{6}$').hasMatch(pin)) return 'Enter 6 digits.';
  if (pin.split('').toSet().length == 1) {
    return 'Use 6 digits that are not all the same.';
  }
  var up = true, down = true;
  for (var i = 1; i < pin.length; i++) {
    final step = pin.codeUnitAt(i) - pin.codeUnitAt(i - 1);
    up &= step == 1;
    down &= step == -1;
  }
  return up || down ? 'Avoid digits in a row, like 123456.' : null;
}

class PinField extends StatelessWidget {
  const PinField({
    required this.controller,
    required this.label,
    this.enabled = true,
    this.autofocus = false,
    this.onSubmitted,
    super.key,
  });
  final TextEditingController controller;
  final String label;
  final bool enabled, autofocus;
  final ValueChanged<String>? onSubmitted;
  @override
  Widget build(BuildContext context) => TextField(
    controller: controller,
    enabled: enabled,
    autofocus: autofocus,
    obscureText: true,
    obscuringCharacter: '●',
    keyboardType: TextInputType.number,
    textAlign: TextAlign.center,
    autofillHints: const <String>[],
    enableSuggestions: false,
    autocorrect: false,
    inputFormatters: [
      FilteringTextInputFormatter.digitsOnly,
      LengthLimitingTextInputFormatter(6),
    ],
    style: Theme.of(context).textTheme.headlineSmall
        ?.copyWith(letterSpacing: 8),
    decoration: InputDecoration(labelText: label),
    onSubmitted: onSubmitted,
  );
}

class _Centered extends StatelessWidget {
  const _Centered({required this.children});
  final List<Widget> children;
  @override
  Widget build(BuildContext context) => SafeArea(
    child: Center(
      child: SingleChildScrollView(
        padding: const EdgeInsets.all(28),
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 440),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: children,
          ),
        ),
      ),
    ),
  );
}

/// Shown each time Budgee opens when the account has a PIN.
class PinUnlockScreen extends ConsumerStatefulWidget {
  const PinUnlockScreen({super.key});
  @override
  ConsumerState<PinUnlockScreen> createState() => _PinUnlockScreenState();
}

class _PinUnlockScreenState extends ConsumerState<PinUnlockScreen> {
  final _pin = TextEditingController();
  bool _busy = false;
  String? _notice;

  @override
  void dispose() {
    _pin.dispose();
    super.dispose();
  }

  Future<void> _unlock() async {
    if (!RegExp(r'^\d{6}$').hasMatch(_pin.text)) {
      setState(() => _notice = 'Enter your 6-digit PIN.');
      return;
    }
    setState(() {
      _busy = true;
      _notice = null;
    });
    try {
      final result = await ref.read(apiProvider).write('/security/pin/verify', {
        'pin': _pin.text,
      }) as Map<String, dynamic>;
      if (!mounted) return;
      ref
          .read(unlockTokenProvider.notifier)
          .set(result['unlockToken'] as String);
      ref.invalidate(securityStatusProvider);
    } on ApiFailure catch (error) {
      // Five wrong PINs end the sign-in; the API client signs out for us.
      if (mounted) {
        setState(() => _notice = error.message);
        _pin.clear();
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _forgot() async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Forgot your PIN?'),
        content: const Text(
          'Budgee will sign you out on all devices and turn the PIN off. '
          'Sign in again with your password and email code, then choose a new PIN.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Cancel'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Sign out and reset'),
          ),
        ],
      ),
    );
    if (confirmed != true || !mounted) return;
    setState(() => _busy = true);
    try {
      await ref.read(apiProvider).write('/security/pin/forgot', {});
      await ref
          .read(authenticationProvider.notifier)
          .signOut(
            notice: 'Sign in with your password and email code to choose a new PIN.',
          );
    } on ApiFailure catch (error) {
      if (mounted) setState(() => _notice = error.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    body: _Centered(
      children: [
        const Icon(Icons.lock_outline, size: 48),
        const SizedBox(height: 16),
        Text(
          'Enter your PIN',
          style: Theme.of(context).textTheme.headlineSmall,
          textAlign: TextAlign.center,
        ),
        const SizedBox(height: 24),
        PinField(
          key: const Key('unlock-pin'),
          controller: _pin,
          label: 'PIN',
          enabled: !_busy,
          autofocus: true,
          onSubmitted: (_) => _busy ? null : _unlock(),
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
          onPressed: _busy ? null : _unlock,
          child: Text(_busy ? 'Checking…' : 'Unlock'),
        ),
        TextButton(
          onPressed: _busy ? null : _forgot,
          child: const Text('Forgot PIN?'),
        ),
        TextButton(
          onPressed: _busy
              ? null
              : () => ref.read(authenticationProvider.notifier).signOut(),
          child: const Text('Sign out'),
        ),
      ],
    ),
  );
}

/// Choose a new PIN: offered once after the first sign-in (with "Not now"),
/// and from More > App PIN.
class PinSetupScreen extends ConsumerStatefulWidget {
  const PinSetupScreen({this.firstTime = false, super.key});
  final bool firstTime;
  @override
  ConsumerState<PinSetupScreen> createState() => _PinSetupScreenState();
}

class _PinSetupScreenState extends ConsumerState<PinSetupScreen> {
  final _pin = TextEditingController(), _again = TextEditingController();
  bool _busy = false;
  String? _notice;

  @override
  void dispose() {
    _pin.dispose();
    _again.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    final problem =
        pinProblem(_pin.text) ??
        (_pin.text == _again.text ? null : 'The two PINs do not match.');
    if (problem != null) {
      setState(() => _notice = problem);
      return;
    }
    setState(() {
      _busy = true;
      _notice = null;
    });
    try {
      final result = await ref.read(apiProvider).write('/security/pin', {
        'pin': _pin.text,
      }) as Map<String, dynamic>;
      if (!mounted) return;
      ref
          .read(unlockTokenProvider.notifier)
          .set(result['unlockToken'] as String);
      ref.invalidate(securityStatusProvider);
      if (!widget.firstTime && mounted) {
        Navigator.pop(context);
        ScaffoldMessenger.of(context)
            .showSnackBar(const SnackBar(content: Text('PIN saved.')));
      }
    } on ApiFailure catch (error) {
      if (mounted) setState(() => _notice = error.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _skip() async {
    setState(() {
      _busy = true;
      _notice = null;
    });
    try {
      await ref.read(apiProvider).write('/security/pin/skip', {});
      if (mounted) ref.invalidate(securityStatusProvider);
    } on ApiFailure catch (error) {
      if (mounted) setState(() => _notice = error.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: widget.firstTime ? null : AppBar(title: const Text('App PIN')),
    body: _Centered(
      children: [
        if (widget.firstTime) ...[
          const Icon(Icons.pin_outlined, size: 48),
          const SizedBox(height: 16),
          Text(
            'Add a PIN?',
            style: Theme.of(context).textTheme.headlineSmall,
            textAlign: TextAlign.center,
          ),
          const SizedBox(height: 12),
        ],
        const Text(
          'Budgee will ask for this 6-digit PIN every time you open it. '
          'You can change or turn it off later in More.',
          textAlign: TextAlign.center,
        ),
        const SizedBox(height: 24),
        PinField(
          key: const Key('new-pin'),
          controller: _pin,
          label: 'New PIN',
          enabled: !_busy,
          autofocus: true,
        ),
        const SizedBox(height: 16),
        PinField(
          key: const Key('confirm-pin'),
          controller: _again,
          label: 'Enter it again',
          enabled: !_busy,
          onSubmitted: (_) => _busy ? null : _save(),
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
          onPressed: _busy ? null : _save,
          child: Text(_busy ? 'Saving…' : 'Save PIN'),
        ),
        if (widget.firstTime)
          TextButton(
            onPressed: _busy ? null : _skip,
            child: const Text('Not now'),
          ),
      ],
    ),
  );
}

/// More > App PIN: add, change or turn off the PIN.
class PinSettingsScreen extends ConsumerWidget {
  const PinSettingsScreen({super.key});
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final async = ref.watch(securityStatusProvider);
    final status = async.value;
    final pin = status?['pin'] as Map<String, dynamic>?;
    final isSet = pin?['set'] == true;
    // Without a status yet, don't claim the PIN is off: show progress or
    // the error with a retry instead.
    if (status == null) {
      return Scaffold(
        appBar: AppBar(title: const Text('App PIN')),
        body: async.hasError && !async.isLoading
            ? ErrorNotice(
                async.error!,
                retry: () => ref.invalidate(securityStatusProvider),
              )
            : const Center(child: CircularProgressIndicator()),
      );
    }
    return Scaffold(
      appBar: AppBar(title: const Text('App PIN')),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: [
          Text(
            isSet
                ? 'PIN is on. Budgee asks for it every time you open the app.'
                : 'PIN is off. Add one so Budgee asks for it every time you open the app.',
          ),
          const SizedBox(height: 16),
          FilledButton(
            onPressed: () => Navigator.push(
              context,
              MaterialPageRoute<void>(builder: (_) => const PinSetupScreen()),
            ),
            child: Text(isSet ? 'Change PIN' : 'Add a PIN'),
          ),
          if (isSet)
            TextButton(
              onPressed: () async {
                try {
                  await ref.read(apiProvider).write('/security/pin/remove', {});
                  ref.invalidate(securityStatusProvider);
                  if (context.mounted) {
                    ScaffoldMessenger.of(context).showSnackBar(
                      const SnackBar(content: Text('PIN turned off.')),
                    );
                  }
                } on ApiFailure catch (error) {
                  if (context.mounted) {
                    ScaffoldMessenger.of(context)
                        .showSnackBar(SnackBar(content: Text(error.message)));
                  }
                }
              },
              child: const Text('Turn off PIN'),
            ),
          const SizedBox(height: 16),
          Text(
            'After 5 wrong PINs, Budgee signs you out on all devices. '
            'Signing in always needs your password and an email code, and lasts up to 15 days.',
            style: Theme.of(context).textTheme.bodySmall,
          ),
        ],
      ),
    );
  }
}
