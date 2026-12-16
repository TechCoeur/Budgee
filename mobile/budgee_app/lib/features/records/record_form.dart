import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';

class RecordForm extends ConsumerStatefulWidget {
  const RecordForm(this.kind, {super.key, this.existing});
  final String kind;
  final Map<String, dynamic>? existing;
  @override
  ConsumerState<RecordForm> createState() => _RecordFormState();
}

class _RecordFormState extends ConsumerState<RecordForm> {
  final _form = GlobalKey<FormState>();
  final _name = TextEditingController(),
      _amount = TextEditingController(),
      _minimum = TextEditingController(),
      _interest = TextEditingController(),
      _category = TextEditingController(text: 'Other'),
      _balanceReason = TextEditingController(),
      _endFee = TextEditingController();
  // BG-63: optional end date and a different end-of-term amount.
  DateTime? _endsOn;
  String _endFeeLabel = 'Balloon payment';
  bool _endFeeReplacesLast = true;
  late final _endsOnField = TextEditingController();
  String _frequency = 'Once';
  String _debtType = 'Loan';
  bool _essential = true, _variable = false, _busy = false, _payday = true;
  DateTime _date = DateTime.now().toUtc().add(const Duration(hours: 8));
  String? _error;
  @override
  void initState() {
    super.initState();
    final item = widget.existing;
    if (item != null) {
      _name.text = item['name'] as String;
      if (widget.kind == 'debt') {
        _amount.text = ((item['balanceMinor'] as int) / 100).toStringAsFixed(2);
        _minimum.text = ((item['minimumMinor'] as int) / 100).toStringAsFixed(
          2,
        );
        final rate = item['annualRateBps'] as int?;
        _interest.text = rate == null ? '' : (rate / 100).toStringAsFixed(2);
        _debtType = item['type'] as String? ?? 'Other';
        _frequency = item['frequency'] as String? ?? 'Once';
        _date = DateTime.tryParse(item['nextDueOn'] as String? ?? '') ?? _date;
        _endsOn = DateTime.tryParse(item['endsOn'] as String? ?? '');
        _endsOnField.text = item['endsOn'] as String? ?? '';
        final fee = item['endFeeMinor'] as int?;
        _endFee.text = fee == null ? '' : (fee / 100).toStringAsFixed(2);
        _endFeeLabel = item['endFeeLabel'] as String? ?? _endFeeLabel;
        _endFeeReplacesLast = item['endFeeReplacesLast'] as bool? ?? true;
      } else {
        _amount.text = ((item['amountMinor'] as int) / 100).toStringAsFixed(2);
        _category.text = item['category'] as String? ?? 'Other';
        _essential = item['kind'] == 'EssentialExpense';
        _variable = item['isVariable'] as bool? ?? false;
      }
    }
  }

  @override
  void dispose() {
    for (final c in [
      _name,
      _amount,
      _minimum,
      _interest,
      _category,
      _balanceReason,
      _dateField,
      _endFee,
      _endsOnField,
    ]) {
      c.dispose();
    }
    super.dispose();
  }

  Widget _money(String label, TextEditingController controller) =>
      TextFormField(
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
      );
  late final _dateField = TextEditingController(text: _dateText);
  String get _dateText => _iso(_date);
  static String _iso(DateTime d) =>
      '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';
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
        if (debt && widget.existing == null)
          'balanceMinor': parseMinor(_amount.text)
        else if (!debt)
          'amountMinor': parseMinor(_amount.text),
        if (debt) 'dueOn': _dateText else 'firstOn': _dateText,
        'frequency': _frequency,
        if (debt) 'minimumMinor': parseMinor(_minimum.text),
        if (debt)
          'annualRateBps': _interest.text.trim().isEmpty
              ? null
              : parseMinor(_interest.text),
        if (debt) 'type': _debtType,
        if (debt) 'endsOn': _endsOn == null ? null : _iso(_endsOn!),
        if (debt && _endsOn != null && _endFee.text.trim().isNotEmpty) ...{
          'endFeeMinor': parseMinor(_endFee.text),
          'endFeeLabel': _endFeeLabel,
          'endFeeReplacesLast': _endFeeReplacesLast,
        },
        if (widget.kind == 'income') 'isPayday': _payday,
        if (widget.kind == 'expense') ...{
          'essential': _essential,
          'category': _category.text.trim(),
          'isVariable': _variable,
        },
      };
      final path = widget.existing != null
          ? '/${debt ? 'debts' : 'expenses'}/${widget.existing!['id']}/future'
          : {
              'income': '/income-sources',
              'debt': '/debts',
              'expense': '/expenses',
            }[widget.kind]!;
      await ref
          .read(apiProvider)
          .write(path, body, method: widget.existing != null ? 'PUT' : 'POST');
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

  Future<void> _cancelFuture() async {
    final id = widget.existing?['id'];
    if (id == null) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(apiProvider).write('/expenses/$id/cancel-future', {});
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

  Future<void> _correctBalance() async {
    if (widget.kind != 'debt' || widget.existing == null) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(apiProvider).write(
        '/debts/${widget.existing!['id']}/balance-correction',
        {
          'newBalanceMinor': parseMinor(_amount.text),
          'reason': _balanceReason.text.trim(),
        },
      );
      if (mounted) {
        refreshFinancials(ref);
        Navigator.pop(context);
      }
    } on ApiFailure catch (e) {
      if (mounted) setState(() => _error = e.message);
    } on FormatException catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  List<Widget> _endOfTermFields(BuildContext context) {
    final today = DateTime.now().toUtc().add(const Duration(hours: 8));
    final first = DateTime(today.year, today.month, today.day);
    return [
      Text(
        'End of term (optional)',
        style: Theme.of(context).textTheme.titleMedium,
      ),
      Row(
        children: [
          Expanded(
            child: DateField(
              controller: _endsOnField,
              label: 'End date (maturity)',
              pickerOnly: true,
              enabled: !_busy,
              firstDate: first,
              lastDate: DateTime(first.year + 50, first.month, first.day),
              onPicked: (selected) {
                if (mounted) setState(() => _endsOn = selected);
              },
            ),
          ),
          if (_endsOn != null)
            IconButton(
              tooltip: 'Remove end date',
              icon: const Icon(Icons.clear),
              onPressed: _busy
                  ? null
                  : () => setState(() {
                      _endsOn = null;
                      _endsOnField.clear();
                      _endFee.clear();
                    }),
            ),
        ],
      ),
      if (_endsOn != null) ...[
        TextFormField(
          controller: _endFee,
          enabled: !_busy,
          onChanged: (_) => setState(() {}),
          keyboardType: const TextInputType.numberWithOptions(decimal: true),
          decoration: const InputDecoration(
            labelText: 'End-of-term amount (PHP)',
            helperText: 'Leave blank if the last payment is the regular one',
          ),
          validator: (v) {
            if (v == null || v.trim().isEmpty) return null;
            try {
              parseMinor(v);
              return null;
            } on FormatException catch (e) {
              return e.message;
            }
          },
        ),
        if (_endFee.text.trim().isNotEmpty ||
            widget.existing?['endFeeMinor'] != null) ...[
          DropdownButtonFormField<String>(
            isExpanded: true,
            style: Theme.of(context).textTheme.bodyLarge,
            initialValue: _endFeeLabel,
            decoration: const InputDecoration(labelText: 'What is it?'),
            items:
                {
                      'Balloon payment',
                      'Final payment',
                      'Closing fee',
                      _endFeeLabel,
                    }
                    .map(
                      (v) => DropdownMenuItem(
                        value: v,
                        child: Text(
                          v,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                    )
                    .toList(),
            onChanged: _busy
                ? null
                : (v) => setState(() {
                    _endFeeLabel = v!;
                    _endFeeReplacesLast = v != 'Closing fee';
                  }),
          ),
          SwitchListTile(
            contentPadding: EdgeInsets.zero,
            title: const Text('Replaces the last regular payment'),
            subtitle: const Text(
              'Turn off for a fee paid on top of the last regular payment.',
            ),
            value: _endFeeReplacesLast,
            onChanged: _busy
                ? null
                : (v) => setState(() => _endFeeReplacesLast = v),
          ),
        ],
        Text(
          'Regular payments stop at the end date. The end-of-term amount is planned on its payday like other dues.',
          style: Theme.of(context).textTheme.bodyMedium!
              .copyWith(color: context.colors.onSurfaceVariant),
        ),
      ],
    ];
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      title: Text(
        widget.existing == null
            ? 'Add ${widget.kind}'
            : 'Edit future ${widget.kind} payments',
      ),
    ),
    body: SingleChildScrollView(
      padding: const EdgeInsets.all(Space.lg),
      child: Form(
        key: _form,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: Space.md,
          children: [
            TextFormField(
              controller: _name,
              enabled: !_busy && widget.existing == null,
              maxLength: 100,
              decoration: const InputDecoration(labelText: 'Name'),
              validator: (v) =>
                  (v?.trim().isNotEmpty ?? false) ? null : 'Enter a name.',
            ),
            if (widget.existing == null || widget.kind != 'debt')
              _money(
                widget.kind == 'debt'
                    ? 'Outstanding balance (PHP)'
                    : 'Amount (PHP)',
                _amount,
              ),
            if (widget.kind == 'expense')
              TextFormField(
                controller: _category,
                decoration: const InputDecoration(labelText: 'Category'),
                validator: (v) => (v?.trim().isNotEmpty ?? false)
                    ? null
                    : 'Enter a category.',
              ),
            if (widget.kind == 'debt') ...[
              _money('Minimum scheduled payment (PHP)', _minimum),
              TextFormField(
                controller: _interest,
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                decoration: const InputDecoration(
                  labelText: 'Annual interest rate (%)',
                  helperText: 'Leave blank if unknown',
                ),
                validator: (v) {
                  if (v == null || v.trim().isEmpty) return null;
                  try {
                    parseMinor(v);
                    return null;
                  } on FormatException catch (e) {
                    return e.message;
                  }
                },
              ),
              DropdownButtonFormField<String>(
                isExpanded: true,
                style: Theme.of(context).textTheme.bodyLarge,
                initialValue: _debtType,
                decoration: const InputDecoration(labelText: 'Debt type'),
                items: {'Loan', 'CreditCard', 'Other', _debtType}
                    .map(
                      (v) => DropdownMenuItem(
                        value: v,
                        child: Text(
                          v == 'CreditCard' ? 'Credit card' : v,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                    )
                    .toList(),
                onChanged: _busy ? null : (v) => setState(() => _debtType = v!),
              ),
            ],
            if (widget.existing == null || widget.kind == 'debt')
              Builder(
                builder: (context) {
                  final today = DateTime.now().toUtc().add(
                    const Duration(hours: 8),
                  );
                  final first = DateTime(today.year, today.month, today.day);
                  return DateField(
                    controller: _dateField,
                    label: widget.kind == 'debt' ? 'Next due date' : 'Date',
                    pickerOnly: true,
                    enabled: !_busy,
                    firstDate: first,
                    lastDate: first.add(const Duration(days: 366)),
                    onPicked: (selected) {
                      if (mounted) setState(() => _date = selected);
                    },
                  );
                },
              ),
            if (widget.existing == null || widget.kind == 'debt')
              DropdownButtonFormField<String>(
                isExpanded: true,
                style: Theme.of(context).textTheme.bodyLarge,
                initialValue: _frequency,
                decoration: const InputDecoration(labelText: 'Repeat'),
                items: ['Once', 'Weekly', 'Biweekly', 'Semimonthly', 'Monthly']
                    .map(
                      (v) => DropdownMenuItem(
                        value: v,
                        child: Text(
                          v,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                    )
                    .toList(),
                onChanged: _busy
                    ? null
                    : (v) => setState(() => _frequency = v!),
              ),
            if (widget.kind == 'debt') ..._endOfTermFields(context),
            if (widget.kind != 'debt')
              Text(
                'Semimonthly uses the 15th and month end. Recurring entries cover the next year.',
                style: Theme.of(context).textTheme.bodyMedium!
                    .copyWith(color: context.colors.onSurfaceVariant),
              ),
            if (widget.kind == 'income')
              SwitchListTile(
                contentPadding: EdgeInsets.zero,
                title: const Text('This is a payday'),
                subtitle: const Text(
                  'Paydays start a payday period in your plan. Turn off for side income that should not split periods.',
                ),
                value: _payday,
                onChanged: _busy ? null : (v) => setState(() => _payday = v),
              ),
            if (widget.kind == 'expense')
              SwitchListTile(
                contentPadding: EdgeInsets.zero,
                title: const Text('Variable estimate'),
                value: _variable,
                onChanged: _busy ? null : (v) => setState(() => _variable = v),
              ),
            if (widget.kind == 'expense')
              SwitchListTile(
                contentPadding: EdgeInsets.zero,
                title: const Text('Essential living expense'),
                value: _essential,
                onChanged: _busy ? null : (v) => setState(() => _essential = v),
              ),
            if (_error != null)
              Text(
                _error!,
                style: TextStyle(color: Theme.of(context).colorScheme.error),
              ),
            FilledButton(
              onPressed: _busy ? null : _save,
              child: Text(_busy ? 'Saving…' : 'Save'),
            ),
            if (widget.kind == 'expense' && widget.existing != null)
              TextButton(
                onPressed: _busy ? null : _cancelFuture,
                child: const Text('Cancel unpaid future expenses'),
              ),
            if (widget.kind == 'debt' && widget.existing != null) ...[
              const SizedBox(height: Space.sm),
              Text(
                'Creditor statement correction',
                style: Theme.of(context).textTheme.titleMedium,
              ),
              _money('Corrected outstanding balance (PHP)', _amount),
              TextFormField(
                controller: _balanceReason,
                decoration: const InputDecoration(
                  labelText: 'Reason or statement reference',
                ),
              ),
              OutlinedButton(
                onPressed: _busy ? null : _correctBalance,
                child: const Text('Record balance correction'),
              ),
            ],
          ],
        ),
      ),
    ),
  );
}
