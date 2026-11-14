import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/money.dart';
import '../../core/providers.dart';

class OpeningBalanceScreen extends ConsumerStatefulWidget {
  const OpeningBalanceScreen({super.key});
  @override
  ConsumerState<OpeningBalanceScreen> createState() => _OpeningState();
}

class _OpeningState extends ConsumerState<OpeningBalanceScreen> {
  final _form = GlobalKey<FormState>();
  final _available = TextEditingController(),
      _buffer = TextEditingController(text: '0'),
      _savings = TextEditingController(text: '0');
  bool _busy = false;
  String? _error;
  @override
  void dispose() {
    _available.dispose();
    _buffer.dispose();
    _savings.dispose();
    super.dispose();
  }

  Widget _field(String label, TextEditingController controller) => Padding(
    padding: const EdgeInsets.only(bottom: 16),
    child: TextFormField(
      controller: controller,
      enabled: !_busy,
      keyboardType: const TextInputType.numberWithOptions(decimal: true),
      decoration: InputDecoration(labelText: label, prefixText: '₱ '),
      validator: (v) {
        try {
          parseMinor(v ?? '');
          return null;
        } on FormatException catch (e) {
          return e.message;
        }
      },
    ),
  );
  Future<void> _save() async {
    if (!_form.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(apiProvider).write('/me', {
        'availableMinor': parseMinor(_available.text),
        'bufferMinor': parseMinor(_buffer.text),
        'plannedSavingsMinor': parseMinor(_savings.text),
      });
      if (mounted) refreshFinancials(ref);
    } on ApiFailure catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      title: const Text('Your starting point'),
      actions: [
        IconButton(
          tooltip: 'Sign out',
          onPressed: () => ref.read(authenticationProvider.notifier).signOut(),
          icon: const Icon(Icons.logout),
        ),
      ],
    ),
    body: SingleChildScrollView(
      padding: const EdgeInsets.all(28),
      child: Form(
        key: _form,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            const Text(
              'Budgee currently supports PHP and Asia/Manila. Enter the money you have available now in pesos. Leave out future paydays and money already spent. These are planning amounts; Budgee does not move money.',
            ),
            const SizedBox(height: 24),
            _field('Confirmed available money', _available),
            _field('Protected buffer', _buffer),
            _field('Planned savings for this month', _savings),
            if (_error != null) Text(_error!),
            const SizedBox(height: 16),
            FilledButton(
              onPressed: _busy ? null : _save,
              child: Text(_busy ? 'Saving…' : 'Create my money plan'),
            ),
          ],
        ),
      ),
    ),
  );
}
