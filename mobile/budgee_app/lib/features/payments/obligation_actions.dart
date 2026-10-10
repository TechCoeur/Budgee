import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/money.dart';
import '../../core/providers.dart';

class ObligationActions extends ConsumerStatefulWidget {
  const ObligationActions(this.item, {super.key});
  final Map<String, dynamic> item;
  @override
  ConsumerState<ObligationActions> createState() => _ActionsState();
}

class _ActionsState extends ConsumerState<ObligationActions> {
  final _form = GlobalKey<FormState>();
  late final _amount = TextEditingController(
    text:
        '${(widget.item['amountMinor'] as int).abs() ~/ 100}.${((widget.item['amountMinor'] as int).abs() % 100).toString().padLeft(2, '0')}',
  );
  bool _busy = false;
  String? _error;
  @override
  void dispose() {
    _amount.dispose();
    super.dispose();
  }

  Future<void> _save(bool payment, {bool release = false}) async {
    if (!release && !_form.currentState!.validate()) return;
    if (payment) {
      final agreed = await showDialog<bool>(
        context: context,
        builder: (context) => AlertDialog(
          title: const Text('Record a payment?'),
          content: const Text(
            'Confirm only a payment you have already made. Budgee records it in your plan and does not send money.',
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context, false),
              child: const Text('Cancel'),
            ),
            FilledButton(
              onPressed: () => Navigator.pop(context, true),
              child: const Text('Record payment'),
            ),
          ],
        ),
      );
      if (agreed != true || !mounted) return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final path =
          '/obligations/${widget.item['id']}/${payment ? 'pay' : 'reservation'}';
      await ref.read(apiProvider).write(path, {
        'amountMinor': release ? 0 : parseMinor(_amount.text),
      }, method: payment ? 'POST' : 'PUT');
      if (mounted) {
        refreshFinancials(ref);
        Navigator.pop(context);
      }
    } on ApiFailure catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: Text(widget.item['name'] as String)),
    body: SingleChildScrollView(
      padding: const EdgeInsets.all(28),
      child: Form(
        key: _form,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text(
              'Due ${widget.item['on']} · ${formatMinor((widget.item['amountMinor'] as int).abs())} remaining',
            ),
            const SizedBox(height: 16),
            Text(
              'Reserved: ${formatMinor(widget.item['reservedMinor'] as int)}. Reserving money is a virtual allocation for this item.',
            ),
            const SizedBox(height: 24),
            TextFormField(
              controller: _amount,
              enabled: !_busy,
              keyboardType: const TextInputType.numberWithOptions(
                decimal: true,
              ),
              decoration: const InputDecoration(labelText: 'Amount (PHP)'),
              validator: (v) {
                try {
                  parseMinor(v ?? '');
                  return null;
                } on FormatException catch (e) {
                  return e.message;
                }
              },
            ),
            if (_error != null)
              Padding(padding: const EdgeInsets.all(16), child: Text(_error!)),
            const SizedBox(height: 24),
            FilledButton(
              onPressed: _busy ? null : () => _save(true),
              child: const Text('Record payment made'),
            ),
            const SizedBox(height: 12),
            OutlinedButton(
              onPressed: _busy ? null : () => _save(false),
              child: const Text('Reserve this amount'),
            ),
            TextButton(
              onPressed: _busy ? null : () => _save(false, release: true),
              child: const Text('Release reservation'),
            ),
          ],
        ),
      ),
    ),
  );
}
