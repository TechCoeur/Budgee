import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';
import '../bills/bills_screen.dart';

/// BG-65: planned early or bulk payments, with money set aside per payday.
final plannedPaymentsProvider = FutureProvider.autoDispose<List<dynamic>>(
  (ref) async =>
      await ref.watch(apiProvider).get('/planned-payments') as List<dynamic>,
);

class PlannedPaymentsScreen extends ConsumerWidget {
  const PlannedPaymentsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final plans = ref.watch(plannedPaymentsProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Planned payments')),
      floatingActionButton: FloatingActionButton.extended(
        onPressed: () async {
          await Navigator.push(
            context,
            MaterialPageRoute<void>(builder: (_) => const PlannedPaymentForm()),
          );
          ref.invalidate(plannedPaymentsProvider);
        },
        icon: const Icon(Icons.add),
        label: const Text('Plan a payment'),
      ),
      body: plans.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorNotice(
          e,
          retry: () => ref.invalidate(plannedPaymentsProvider),
        ),
        data: (items) => ListView(
          padding: const EdgeInsets.fromLTRB(Space.md, Space.sm, Space.md, 96),
          children: [
            Text(
              'Save up for an early or bulk payment on a loan, card or bill. '
              'Budgee sets money aside from each payday until the target date '
              'and keeps it out of safe-to-spend. Nothing is paid until you '
              'record the payment.',
              style: Theme.of(context).textTheme.bodyMedium!
                  .copyWith(color: context.colors.onSurfaceVariant),
            ),
            const SizedBox(height: Space.sm),
            if (items.isEmpty)
              const Padding(
                padding: EdgeInsets.symmetric(vertical: Space.md),
                child: Text('No planned payments yet.'),
              ),
            for (final plan in items.cast<Map<String, dynamic>>())
              PlannedPaymentCard(plan),
          ],
        ),
      ),
    );
  }
}

class PlannedPaymentCard extends ConsumerWidget {
  const PlannedPaymentCard(this.plan, {super.key});
  final Map<String, dynamic> plan;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final text = Theme.of(context).textTheme;
    final status = plan['status'] as String;
    final active = status == 'Active';
    final target = plan['targetMinor'] as int;
    final saved = plan['accumulatedMinor'] as int;
    final interest = plan['interestSavedMinor'] as int?;
    final slots = (plan['slots'] as List<dynamic>).cast<Map<String, dynamic>>();
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(Space.md),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                Expanded(
                  child: Text(
                    '${plan['name']}',
                    style: text.titleMedium,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                  ),
                ),
                if (!active)
                  Chip(
                    label: Text(status == 'Completed' ? 'Paid' : 'Cancelled'),
                  ),
              ],
            ),
            Text(
              '${formatMinor(target)} by ${formatDay(plan['targetOn'])}'
              '${plan['targetName'] == null ? '' : ' · ${plan['targetName']}'}',
            ),
            if (active) ...[
              const SizedBox(height: Space.sm),
              LinearProgressIndicator(value: target == 0 ? 0 : saved / target),
              const SizedBox(height: Space.xs),
              Text(
                'Set aside so far ${formatMinor(saved)} · '
                '${formatMinor(plan['remainingMinor'] as int)} to go',
                style: text.bodySmall,
              ),
              if (plan['fixedFallsShort'] == true)
                Text(
                  'The fixed amount does not reach the target in time, so the last payday sets aside the rest.',
                  style: text.bodySmall!.copyWith(color: context.colors.error),
                ),
              const SizedBox(height: Space.xs),
              for (final slot in slots)
                Text(
                  '${slot['accumulated'] == true ? '✓' : '•'} '
                  '${slot['on'] == isoDayToday() ? 'Today' : formatDay(slot['on'])}: '
                  '${formatMinor(slot['amountMinor'] as int)}',
                  style: text.bodySmall,
                ),
            ],
            if (interest != null && interest > 0)
              Padding(
                padding: const EdgeInsets.only(top: Space.xs),
                child: Text(
                  'Estimated interest saved ${formatMinor(interest)}',
                  style: TextStyle(color: context.positiveText),
                ),
              ),
            if (active)
              Wrap(
                spacing: Space.sm,
                children: [
                  FilledButton(
                    onPressed: () => _complete(context, ref),
                    child: const Text('Record payment'),
                  ),
                  TextButton(
                    onPressed: () async {
                      await Navigator.push(
                        context,
                        MaterialPageRoute<void>(
                          builder: (_) => PlannedPaymentForm(existing: plan),
                        ),
                      );
                      ref.invalidate(plannedPaymentsProvider);
                    },
                    child: const Text('Edit'),
                  ),
                  TextButton(
                    onPressed: () => _cancel(context, ref),
                    child: const Text('Cancel plan'),
                  ),
                ],
              ),
          ],
        ),
      ),
    );
  }

  Future<void> _run(
    BuildContext context,
    WidgetRef ref,
    String path,
    Map<String, dynamic> body,
  ) async {
    try {
      await ref.read(apiProvider).write(path, body);
      refreshFinancials(ref);
      ref.invalidate(plannedPaymentsProvider);
    } on ApiFailure catch (e) {
      if (context.mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.message)));
      }
    }
  }

  Future<void> _cancel(BuildContext context, WidgetRef ref) async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Cancel this plan?'),
        content: const Text(
          'The money set aside goes back to safe-to-spend. Nothing is paid.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Keep plan'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Cancel plan'),
          ),
        ],
      ),
    );
    if (ok == true && context.mounted) {
      await _run(context, ref, '/planned-payments/${plan['id']}/cancel', {});
    }
  }

  Future<void> _complete(BuildContext context, WidgetRef ref) async {
    final debt = plan['targetKind'] == 'Debt';
    final amount = TextEditingController(
      text: ((plan['targetMinor'] as int) / 100).toStringAsFixed(2),
    );
    final principal = TextEditingController(text: amount.text);
    final interest = TextEditingController(text: '0.00');
    var unknown = false;
    final body = await showDialog<Map<String, dynamic>>(
      context: context,
      builder: (context) => StatefulBuilder(
        builder: (context, setState) => AlertDialog(
          title: const Text('Record the payment'),
          content: SingleChildScrollView(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                const Text(
                  'Only record this after you have paid. The set-aside is released and the payment is saved like any other.',
                ),
                const SizedBox(height: Space.md),
                TextField(
                  controller: amount,
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  decoration: const InputDecoration(
                    labelText: 'Amount paid (PHP)',
                  ),
                ),
                if (debt) ...[
                  CheckboxListTile(
                    contentPadding: EdgeInsets.zero,
                    value: unknown,
                    title: const Text("I don't know the principal split yet"),
                    onChanged: (v) => setState(() => unknown = v ?? false),
                  ),
                  if (!unknown) ...[
                    TextField(
                      controller: principal,
                      keyboardType: const TextInputType.numberWithOptions(
                        decimal: true,
                      ),
                      decoration: const InputDecoration(
                        labelText: 'Principal (PHP)',
                      ),
                    ),
                    TextField(
                      controller: interest,
                      keyboardType: const TextInputType.numberWithOptions(
                        decimal: true,
                      ),
                      decoration: const InputDecoration(
                        labelText: 'Interest and fees (PHP)',
                      ),
                    ),
                  ],
                ],
              ],
            ),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context),
              child: const Text('Not yet'),
            ),
            FilledButton(
              onPressed: () {
                try {
                  Navigator.pop(context, {
                    'amountMinor': parseMinor(amount.text),
                    if (debt && unknown) 'allocationUnknown': true,
                    if (debt && !unknown) ...{
                      'principalMinor': parseMinor(principal.text),
                      'interestMinor': parseMinor(interest.text),
                      'feesMinor': 0,
                    },
                  });
                } on FormatException catch (e) {
                  ScaffoldMessenger.of(context)
                      .showSnackBar(SnackBar(content: Text(e.message)));
                }
              },
              child: const Text('Record'),
            ),
          ],
        ),
      ),
    );
    if (body != null && context.mounted) {
      await _run(
        context,
        ref,
        '/planned-payments/${plan['id']}/complete',
        body,
      );
    }
  }
}

String isoDayToday() {
  final now = DateTime.now().toUtc().add(const Duration(hours: 8));
  return '${now.year.toString().padLeft(4, '0')}-${now.month.toString().padLeft(2, '0')}-${now.day.toString().padLeft(2, '0')}';
}

class PlannedPaymentForm extends ConsumerStatefulWidget {
  const PlannedPaymentForm({super.key, this.existing});
  final Map<String, dynamic>? existing;
  @override
  ConsumerState<PlannedPaymentForm> createState() => _PlannedPaymentFormState();
}

class _PlannedPaymentFormState extends ConsumerState<PlannedPaymentForm> {
  final _form = GlobalKey<FormState>();
  final _name = TextEditingController(),
      _amount = TextEditingController(),
      _fixed = TextEditingController();
  late final _dateField = TextEditingController(text: _iso(_date));
  DateTime _date = DateTime.now().toUtc().add(const Duration(days: 60));
  String? _target; // 'debt:<id>' or 'bill:<obligation id>'
  String _mode = 'Even';
  bool _busy = false;
  String? _error;

  static String _iso(DateTime d) =>
      '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';

  @override
  void initState() {
    super.initState();
    final p = widget.existing;
    if (p != null) {
      _name.text = '${p['name']}';
      _amount.text = ((p['targetMinor'] as int) / 100).toStringAsFixed(2);
      _date = DateTime.parse(p['targetOn'] as String);
      _dateField.text = p['targetOn'] as String;
      _mode = p['mode'] as String? ?? 'Even';
      final fixed = p['fixedMinor'] as int?;
      _fixed.text = fixed == null ? '' : (fixed / 100).toStringAsFixed(2);
      _target = p['debtId'] != null
          ? 'debt:${p['debtId']}'
          : 'bill:${p['obligationId']}';
    }
  }

  @override
  void dispose() {
    for (final c in [_name, _amount, _fixed, _dateField]) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> _save() async {
    if (!_form.currentState!.validate() || _target == null) {
      if (_target == null) setState(() => _error = 'Choose what to pay.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    final [kind, id] = _target!.split(':');
    try {
      final existing = widget.existing;
      await ref.read(apiProvider).write(
        existing == null
            ? '/planned-payments'
            : '/planned-payments/${existing['id']}',
        {
          'name': _name.text.trim().isEmpty ? null : _name.text.trim(),
          if (kind == 'debt') 'debtId': id else 'obligationId': id,
          'targetMinor': parseMinor(_amount.text),
          'targetOn': _iso(_date),
          'mode': _mode,
          'fixedMinor': _mode == 'Fixed' ? parseMinor(_fixed.text) : null,
        },
        method: existing == null ? 'POST' : 'PUT',
      );
      if (mounted) {
        refreshFinancials(ref);
        ref.invalidate(plannedPaymentsProvider);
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

  @override
  Widget build(BuildContext context) {
    final debts = ref.watch(recordsProvider('/debts'));
    final bills = ref.watch(billsProvider);
    final today = DateTime.now().toUtc().add(const Duration(hours: 8));
    final first = DateTime(today.year, today.month, today.day);
    final options = <DropdownMenuItem<String>>[
      for (final d in (debts.value ?? const []).cast<Map<String, dynamic>>())
        if ((d['balanceMinor'] as int) > 0)
          DropdownMenuItem(
            value: 'debt:${d['id']}',
            child: Text(
              '${d['name']} · balance ${formatMinor(d['balanceMinor'] as int)}',
              overflow: TextOverflow.ellipsis,
            ),
          ),
      for (final b in (bills.value ?? const []).cast<Map<String, dynamic>>())
        if (b['nextId'] != null)
          DropdownMenuItem(
            value: 'bill:${b['nextId']}',
            child: Text(
              '${b['name']} · due ${formatDay(b['nextDueOn'])}',
              overflow: TextOverflow.ellipsis,
            ),
          ),
    ];
    if (_target != null && !options.any((o) => o.value == _target)) {
      options.add(
        DropdownMenuItem(
          value: _target,
          child: Text(
            '${widget.existing?['targetName'] ?? 'Current target'}',
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
          ),
        ),
      );
    }
    return Scaffold(
      appBar: AppBar(
        title: Text(
          widget.existing == null ? 'Plan a payment' : 'Edit planned payment',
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
              DropdownButtonFormField<String>(
                isExpanded: true,
                initialValue: _target,
                decoration: const InputDecoration(labelText: 'What to pay'),
                items: options,
                onChanged: _busy ? null : (v) => setState(() => _target = v),
              ),
              TextFormField(
                controller: _amount,
                enabled: !_busy,
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                decoration: const InputDecoration(
                  labelText: 'Amount to pay (PHP)',
                ),
                validator: (v) {
                  try {
                    parseMinor(v ?? '');
                    return null;
                  } on FormatException catch (e) {
                    return e.message;
                  }
                },
              ),
              DateField(
                controller: _dateField,
                label: 'Pay by',
                pickerOnly: true,
                enabled: !_busy,
                firstDate: first,
                lastDate: first.add(const Duration(days: 366)),
                onPicked: (selected) {
                  if (mounted) setState(() => _date = selected);
                },
              ),
              SegmentedButton<String>(
                segments: const [
                  ButtonSegment(value: 'Even', label: Text('Split evenly')),
                  ButtonSegment(
                    value: 'Fixed',
                    label: Text('Fixed per payday'),
                  ),
                ],
                selected: {_mode},
                onSelectionChanged: _busy
                    ? null
                    : (v) => setState(() => _mode = v.single),
              ),
              if (_mode == 'Fixed')
                TextFormField(
                  controller: _fixed,
                  enabled: !_busy,
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  decoration: const InputDecoration(
                    labelText: 'Set aside each payday (PHP)',
                  ),
                  validator: (v) {
                    try {
                      parseMinor(v ?? '');
                      return null;
                    } on FormatException catch (e) {
                      return e.message;
                    }
                  },
                ),
              Text(
                _mode == 'Even'
                    ? 'Budgee splits the amount across today and each payday before the date.'
                    : 'Budgee sets aside this amount today and on each payday until the amount is reached.',
                style: Theme.of(context).textTheme.bodyMedium!
                    .copyWith(color: context.colors.onSurfaceVariant),
              ),
              TextFormField(
                controller: _name,
                enabled: !_busy,
                maxLength: 100,
                decoration: const InputDecoration(
                  labelText: 'Name (optional)',
                  hintText: 'For example Pay off car loan early',
                ),
              ),
              if (_error != null)
                Text(
                  _error!,
                  style: TextStyle(color: Theme.of(context).colorScheme.error),
                ),
              FilledButton(
                onPressed: _busy ? null : _save,
                child: Text(_busy ? 'Saving…' : 'Save plan'),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
