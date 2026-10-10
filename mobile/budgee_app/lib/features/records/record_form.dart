import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/money.dart';
import '../../core/providers.dart';

class RecordForm extends ConsumerStatefulWidget {
  const RecordForm(this.kind, {super.key});
  final String kind;
  @override
  ConsumerState<RecordForm> createState() => _RecordFormState();
}

class _RecordFormState extends ConsumerState<RecordForm> {
  final _form = GlobalKey<FormState>();
  final _name = TextEditingController(),
      _amount = TextEditingController(),
      _minimum = TextEditingController(),
      _interest = TextEditingController(text: '0');
  String _frequency = 'Once';
  bool _essential = true, _busy = false;
  DateTime _date = DateTime.now().toUtc().add(const Duration(hours: 8));
  String? _error;
  @override
  void dispose() {
    for (final c in [_name, _amount, _minimum, _interest]) {
      c.dispose();
    }
    super.dispose();
  }

  Widget _money(String label, TextEditingController controller) => Padding(
    padding: const EdgeInsets.only(top: 16),
    child: TextFormField(
      controller: controller,
      enabled: !_busy,
      keyboardType: const TextInputType.numberWithOptions(decimal: true),
      decoration: InputDecoration(labelText: label),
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
  String get _dateText =>
      '${_date.year.toString().padLeft(4, '0')}-${_date.month.toString().padLeft(2, '0')}-${_date.day.toString().padLeft(2, '0')}';
  Future<void> _save() async {
    if (!_form.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final debt = widget.kind == 'debt';
      final body = <String, dynamic>{
        'name': _name.text.trim(),
        if (debt)
          'balanceMinor': parseMinor(_amount.text)
        else
          'amountMinor': parseMinor(_amount.text),
        if (debt) 'dueOn': _dateText else 'firstOn': _dateText,
        if (!debt) 'frequency': _frequency,
        if (debt) 'minimumMinor': parseMinor(_minimum.text),
        if (debt) 'annualRateBps': parseMinor(_interest.text),
        if (widget.kind == 'expense') 'essential': _essential,
      };
      final path = {
        'income': '/income-sources',
        'debt': '/debts',
        'expense': '/expenses',
      }[widget.kind]!;
      await ref.read(apiProvider).write(path, body);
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
    appBar: AppBar(title: Text('Add ${widget.kind}')),
    body: SingleChildScrollView(
      padding: const EdgeInsets.all(28),
      child: Form(
        key: _form,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            TextFormField(
              controller: _name,
              enabled: !_busy,
              maxLength: 100,
              decoration: const InputDecoration(labelText: 'Name'),
              validator: (v) =>
                  (v?.trim().isNotEmpty ?? false) ? null : 'Enter a name.',
            ),
            _money(
              widget.kind == 'debt'
                  ? 'Outstanding balance (PHP)'
                  : 'Amount (PHP)',
              _amount,
            ),
            if (widget.kind == 'debt') ...[
              _money('Minimum scheduled payment (PHP)', _minimum),
              _money('Annual interest rate (%)', _interest),
            ],
            const SizedBox(height: 16),
            OutlinedButton(
              onPressed: _busy
                  ? null
                  : () async {
                      final today = DateTime.now().toUtc().add(
                        const Duration(hours: 8),
                      );
                      final selected = await showDatePicker(
                        context: context,
                        initialDate: _date,
                        firstDate: DateTime(today.year, today.month, today.day),
                        lastDate: today.add(const Duration(days: 365)),
                      );
                      if (selected != null && mounted) {
                        setState(() => _date = selected);
                      }
                    },
              child: Text('Date: $_dateText'),
            ),
            if (widget.kind != 'debt')
              DropdownButtonFormField<String>(
                initialValue: _frequency,
                decoration: const InputDecoration(labelText: 'Repeat'),
                items: ['Once', 'Weekly', 'Biweekly', 'Semimonthly', 'Monthly']
                    .map((v) => DropdownMenuItem(value: v, child: Text(v)))
                    .toList(),
                onChanged: _busy
                    ? null
                    : (v) => setState(() => _frequency = v!),
              ),
            if (widget.kind != 'debt')
              const Padding(
                padding: EdgeInsets.symmetric(vertical: 12),
                child: Text(
                  'Semimonthly uses the 15th and month end. Recurring entries cover the next year.',
                ),
              ),
            if (widget.kind == 'expense')
              SwitchListTile(
                title: const Text('Essential living expense'),
                value: _essential,
                onChanged: _busy ? null : (v) => setState(() => _essential = v),
              ),
            if (_error != null)
              Padding(padding: const EdgeInsets.all(12), child: Text(_error!)),
            const SizedBox(height: 24),
            FilledButton(
              onPressed: _busy ? null : _save,
              child: Text(_busy ? 'Saving…' : 'Save'),
            ),
          ],
        ),
      ),
    ),
  );
}
