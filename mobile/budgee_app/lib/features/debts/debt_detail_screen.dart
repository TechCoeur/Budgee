import 'dart:convert';

import 'package:flutter/material.dart';

import 'ai_commentary.dart';
import 'end_of_term.dart';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';
import '../cards/approval_slip_picker.dart';
import '../records/record_form.dart';

/// BG-56: payments, receipts and progress for one debt or loan.
final debtHistoryProvider = FutureProvider.autoDispose
    .family<Map<String, dynamic>, String>(
      (ref, id) async =>
          await ref.watch(apiProvider).get('/debts/$id/payments')
              as Map<String, dynamic>,
    );
final debtReportProvider = FutureProvider.autoDispose
    .family<Map<String, dynamic>, String>(
      (ref, query) async =>
          await ref.watch(apiProvider).get('/debts/$query')
              as Map<String, dynamic>,
    );

DateTime manilaToday() {
  final now = DateTime.now().toUtc().add(const Duration(hours: 8));
  return DateTime(now.year, now.month, now.day);
}

/// Report periods offered on the debt screen, as (label, from, to).
List<(String, DateTime, DateTime)> reportPeriods(DateTime today) => [
  ('This month', DateTime(today.year, today.month), today),
  (
    'Last month',
    DateTime(today.year, today.month - 1),
    DateTime(today.year, today.month, 0),
  ),
  ('Last 90 days', today.subtract(const Duration(days: 89)), today),
];

String paymentSplit(Map<String, dynamic> payment) {
  if (payment['principalImpact'] == 'unknown') {
    return 'Split unknown · principal not reduced until reconciled';
  }
  final parts = [
    'Principal ${formatMinor(payment['principalMinor'] as int)}',
    if ((payment['interestMinor'] as int? ?? 0) > 0)
      'Interest ${formatMinor(payment['interestMinor'] as int)}',
    if ((payment['feesMinor'] as int? ?? 0) > 0)
      'Fees ${formatMinor(payment['feesMinor'] as int)}',
  ];
  return parts.join(' · ');
}

class DebtDetailScreen extends ConsumerStatefulWidget {
  const DebtDetailScreen(this.debt, {super.key});
  final Map<String, dynamic> debt;
  @override
  ConsumerState<DebtDetailScreen> createState() => _DebtDetailState();
}

class _DebtDetailState extends ConsumerState<DebtDetailScreen> {
  int _period = 0;
  bool _busy = false;
  String get _id => widget.debt['id'] as String;

  void _refresh() {
    ref.invalidate(debtHistoryProvider(_id));
    ref.invalidate(debtReportProvider);
    refreshFinancials(ref);
  }

  void _message(String text) {
    if (mounted) {
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(text)));
    }
  }

  Future<void> _receipt(Map<String, dynamic> payment) async {
    try {
      final result =
          await ref.read(apiProvider).get('/payments/${payment['id']}/receipt')
              as Map<String, dynamic>;
      if (!mounted) return;
      await showDialog<void>(
        context: context,
        builder: (dialog) => AlertDialog(
          title: Text(result['fileName'] as String),
          content: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 600, maxHeight: 600),
            child: Image.memory(base64Decode(result['data'] as String)),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(dialog),
              child: const Text('Close'),
            ),
          ],
        ),
      );
    } on ApiFailure catch (e) {
      _message(e.message);
    }
  }

  Future<void> _reverse(Map<String, dynamic> payment) async {
    final reason = TextEditingController();
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (dialog) => AlertDialog(
        title: const Text('Reverse this payment?'),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Text(
              'The original ${formatMinor(payment['amountMinor'] as int)} payment stays in your history. '
              'A linked reversal returns the cash and any known principal.',
            ),
            const SizedBox(height: Space.md),
            TextField(
              controller: reason,
              maxLength: 100,
              decoration: const InputDecoration(labelText: 'Reason'),
            ),
          ],
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(dialog, false),
            child: const Text('Keep payment'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(dialog, true),
            child: const Text('Reverse'),
          ),
        ],
      ),
    );
    final text = reason.text.trim();
    reason.dispose();
    if (confirmed != true || !mounted) return;
    if (text.isEmpty) return _message('Enter a reason for the reversal.');
    setState(() => _busy = true);
    try {
      await ref.read(apiProvider).write('/payments/${payment['id']}/reverse', {
        'reason': text,
      });
      _refresh();
    } on ApiFailure catch (e) {
      _message(e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final history = ref.watch(debtHistoryProvider(_id));
    final period = reportPeriods(manilaToday())[_period];
    final report = ref.watch(
      debtReportProvider(
        '$_id/report?from=${isoDay(period.$2)}&to=${isoDay(period.$3)}',
      ),
    );
    return Scaffold(
      appBar: AppBar(
        title: Text(widget.debt['name'] as String),
        actions: [
          IconButton(
            tooltip: 'Edit debt',
            icon: const Icon(Icons.edit_outlined),
            onPressed: () => Navigator.push(
              context,
              MaterialPageRoute<void>(
                builder: (_) => RecordForm('debt', existing: widget.debt),
              ),
            ),
          ),
        ],
      ),
      floatingActionButton: FloatingActionButton.extended(
        onPressed: _busy
            ? null
            : () async {
                await Navigator.push(
                  context,
                  MaterialPageRoute<void>(
                    builder: (_) => RecordDebtPaymentScreen(widget.debt),
                  ),
                );
                if (mounted) _refresh();
              },
        icon: const Icon(Icons.add),
        label: const Text('Record payment'),
      ),
      body: history.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorNotice(
          e,
          retry: () => ref.invalidate(debtHistoryProvider(_id)),
        ),
        data: (data) {
          final payments = (data['payments'] as List<dynamic>)
              .cast<Map<String, dynamic>>();
          return ListView(
            padding: const EdgeInsets.fromLTRB(
              Space.md,
              Space.sm,
              Space.md,
              96,
            ),
            children: [
              MoneyCard(
                'Verified principal balance',
                formatMinor(data['verifiedPrincipalMinor'] as int),
                'Reduced only by confirmed principal or an audited balance correction.',
                hero: true,
              ),
              if (endOfTermSummary(widget.debt) case final term?)
                Padding(
                  padding: const EdgeInsets.only(top: Space.sm),
                  child: Row(
                    children: [
                      const Icon(Icons.event_outlined, size: 18),
                      const SizedBox(width: Space.sm),
                      Expanded(child: Text(term)),
                    ],
                  ),
                ),
              const SectionHeading('Progress'),
              Wrap(
                spacing: Space.sm,
                children: [
                  for (final (index, p) in reportPeriods(manilaToday()).indexed)
                    ChoiceChip(
                      label: Text(p.$1),
                      selected: _period == index,
                      onSelected: (_) => setState(() => _period = index),
                    ),
                ],
              ),
              report.when(
                loading: () => const Padding(
                  padding: EdgeInsets.all(Space.md),
                  child: Center(child: CircularProgressIndicator()),
                ),
                error: (e, _) => ErrorNotice(
                  e,
                  retry: () => ref.invalidate(debtReportProvider),
                ),
                data: (r) => DebtReportCard(r),
              ),
              AiCommentaryCard(
                debtId: _id,
                from: isoDay(period.$2),
                to: isoDay(period.$3),
              ),
              const SectionHeading('Payment history'),
              if (payments.isEmpty)
                const Padding(
                  padding: EdgeInsets.symmetric(vertical: Space.md),
                  child: Text(
                    'No payments recorded yet. Use Record payment after you pay.',
                  ),
                ),
              for (final payment in payments)
                Card(
                  child: ListTile(
                    isThreeLine: true,
                    title: Text(
                      '${formatMinor(payment['amountMinor'] as int)} · ${formatDay(payment['actualOn'])}',
                    ),
                    subtitle: Text(
                      [
                        paymentSplit(payment),
                        if (payment['reference'] case final String reference
                            when reference.isNotEmpty)
                          'Ref $reference',
                        if (payment['obligationKind'] == 'DebtAdditional')
                          'Additional payment'
                        else
                          'For due date ${formatDay(payment['obligationDueOn'])}',
                        if (payment['status'] == 'reversed')
                          'Reversed'
                        else if (payment['status'] == 'corrected')
                          'Corrected · net ${formatMinor(payment['netAmountMinor'] as int)}',
                      ].join('\n'),
                    ),
                    trailing: PopupMenuButton<String>(
                      enabled: !_busy,
                      onSelected: (action) => action == 'receipt'
                          ? _receipt(payment)
                          : _reverse(payment),
                      itemBuilder: (_) => [
                        if (payment['hasReceipt'] == true)
                          const PopupMenuItem(
                            value: 'receipt',
                            child: Text('View receipt'),
                          ),
                        if (payment['status'] == 'confirmed')
                          const PopupMenuItem(
                            value: 'reverse',
                            child: Text('Reverse payment'),
                          ),
                      ],
                    ),
                  ),
                ),
            ],
          );
        },
      ),
    );
  }
}

class DebtReportCard extends StatelessWidget {
  const DebtReportCard(this.report, {super.key});
  final Map<String, dynamic> report;

  Widget _row(String label, int minor, {bool bold = false}) => Padding(
    padding: const EdgeInsets.symmetric(vertical: 2),
    child: Row(
      children: [
        Expanded(child: Text(label)),
        Text(
          formatMinor(minor),
          style: bold ? const TextStyle(fontWeight: FontWeight.bold) : null,
        ),
      ],
    ),
  );

  @override
  Widget build(BuildContext context) {
    final uncertainties = report['uncertainties'] as List<dynamic>;
    final events = report['events'] as List<dynamic>;
    final unknown = report['unknownAllocationMinor'] as int;
    final corrections = report['correctionsMinor'] as int;
    final adjustment = report['balanceAdjustmentMinor'] as int;
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(Space.md),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              '${formatDay(report['from'])} to ${formatDay(report['to'])}',
              style: Theme.of(context).textTheme.bodySmall,
            ),
            _row('Total paid', report['totalPaidMinor'] as int),
            _row(
              'Known principal reduction',
              report['netKnownPrincipalReductionMinor'] as int,
              bold: true,
            ),
            _row('Interest', report['interestMinor'] as int),
            _row('Fees', report['feesMinor'] as int),
            if (unknown > 0) _row('Split unknown', unknown),
            if (corrections > 0) _row('Reversed or corrected', corrections),
            if (adjustment != 0) _row('Balance corrections', adjustment),
            _row('Due in period', report['dueMinor'] as int),
            _row('Paid toward due', report['paidTowardDueMinor'] as int),
            _row(
              'Remaining verified principal',
              report['remainingVerifiedPrincipalMinor'] as int,
            ),
            for (final note in uncertainties)
              Padding(
                padding: const EdgeInsets.only(top: Space.sm),
                child: Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Icon(
                      Icons.info_outline,
                      size: 18,
                      color: context.colors.onSurfaceVariant,
                    ),
                    const SizedBox(width: Space.sm),
                    Expanded(child: Text('$note')),
                  ],
                ),
              ),
            if (events.isNotEmpty)
              ExpansionTile(
                tilePadding: EdgeInsets.zero,
                title: Text('${events.length} events in this period'),
                children: [
                  for (final e in events)
                    ListTile(
                      dense: true,
                      contentPadding: EdgeInsets.zero,
                      title: Text(
                        '${formatDay(e['on'])} · ${_eventLabel(e['kind'] as String)}',
                      ),
                      subtitle: (e['note'] as String).isEmpty
                          ? null
                          : Text(e['note'] as String),
                      trailing: Text(formatMinor(e['amountMinor'] as int)),
                    ),
                ],
              ),
          ],
        ),
      ),
    );
  }

  static String _eventLabel(String kind) => switch (kind) {
    'payment' => 'Payment',
    'reversal' => 'Reversal',
    'refund' => 'Refund',
    'adjustment' => 'Payment adjustment',
    'balance_adjustment' => 'Balance correction',
    _ => kind,
  };
}

class RecordDebtPaymentScreen extends ConsumerStatefulWidget {
  const RecordDebtPaymentScreen(this.debt, {super.key});
  final Map<String, dynamic> debt;
  @override
  ConsumerState<RecordDebtPaymentScreen> createState() =>
      _RecordDebtPaymentState();
}

class _RecordDebtPaymentState extends ConsumerState<RecordDebtPaymentScreen> {
  final _form = GlobalKey<FormState>();
  final _amount = TextEditingController(),
      _principal = TextEditingController(),
      _interest = TextEditingController(),
      _fees = TextEditingController(),
      _reference = TextEditingController();
  late final _date = TextEditingController(text: isoDay(manilaToday()));
  String? _obligationId;
  bool _knownSplit = true, _saving = false;
  Map<String, dynamic>? _receipt;
  String? _error;

  @override
  void dispose() {
    for (final c in [
      _amount,
      _principal,
      _interest,
      _fees,
      _reference,
      _date,
    ]) {
      c.dispose();
    }
    super.dispose();
  }

  String? _money(String? value, {bool optional = false}) {
    if (optional && (value ?? '').trim().isEmpty) return null;
    try {
      parseMinor(value ?? '');
      return null;
    } on FormatException catch (e) {
      return e.message;
    }
  }

  int _optional(TextEditingController c) =>
      c.text.trim().isEmpty ? 0 : parseMinor(c.text);

  Future<void> _pickReceipt() async {
    try {
      final picked = await pickApprovalSlip();
      if (picked != null && mounted) {
        setState(() {
          _receipt = picked;
          _error = null;
        });
      }
    } on FormatException catch (e) {
      if (mounted) setState(() => _error = e.message);
    }
  }

  Future<void> _save() async {
    setState(() => _error = null);
    if (!_form.currentState!.validate()) return;
    final amount = parseMinor(_amount.text);
    if (_knownSplit &&
        parseMinor(_principal.text) + _optional(_interest) + _optional(_fees) !=
            amount) {
      setState(
        () => _error =
            'Principal, interest and fees must add up to the amount paid.',
      );
      return;
    }
    setState(() => _saving = true);
    try {
      await ref.read(apiProvider).write(
        '/debts/${widget.debt['id']}/payments',
        {
          'amountMinor': amount,
          'actualOn': _date.text,
          'obligationId': _obligationId,
          'allocationUnknown': !_knownSplit,
          if (_knownSplit) ...{
            'principalMinor': parseMinor(_principal.text),
            'interestMinor': _optional(_interest),
            'feesMinor': _optional(_fees),
          },
          'reference': _reference.text.trim().isEmpty
              ? null
              : _reference.text.trim(),
          'receipt': _receipt,
        },
      );
      if (mounted) Navigator.pop(context);
    } on ApiFailure catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final obligations = ref.watch(recordsProvider('/obligations'));
    final today = manilaToday();
    final due =
        (obligations.value ?? const [])
            .cast<Map<String, dynamic>>()
            .where(
              (o) =>
                  o['debtId'] == widget.debt['id'] &&
                  o['isCancelled'] != true &&
                  o['kind'] != 'DebtAdditional' &&
                  (o['amountMinor'] as int) > (o['paidMinor'] as int),
            )
            .toList()
          ..sort(
            (a, b) => (a['dueOn'] as String).compareTo(b['dueOn'] as String),
          );
    return Scaffold(
      appBar: AppBar(title: Text('Pay ${widget.debt['name']}')),
      body: Form(
        key: _form,
        child: SingleChildScrollView(
          padding: const EdgeInsets.all(Space.lg),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            spacing: Space.md,
            children: [
              TextFormField(
                controller: _amount,
                enabled: !_saving,
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                decoration: const InputDecoration(
                  labelText: 'Amount paid (PHP)',
                ),
                validator: _money,
              ),
              DateField(
                controller: _date,
                label: 'Payment date',
                pickerOnly: true,
                enabled: !_saving,
                firstDate: today.subtract(const Duration(days: 366)),
                lastDate: today,
              ),
              DropdownButtonFormField<String?>(
                style: Theme.of(context).textTheme.bodyLarge,
                isExpanded: true,
                initialValue: _obligationId,
                decoration: const InputDecoration(labelText: 'Apply to'),
                items: [
                  const DropdownMenuItem(
                    value: null,
                    child: Text(
                      'Additional payment (not scheduled)',
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                  for (final o in due)
                    DropdownMenuItem(
                      value: o['id'] as String,
                      child: Text(
                        'Due ${formatDay(o['dueOn'])} · ${formatMinor((o['amountMinor'] as int) - (o['paidMinor'] as int))} left',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                      ),
                    ),
                ],
                onChanged: _saving
                    ? null
                    : (v) => setState(() => _obligationId = v),
              ),
              SwitchListTile(
                contentPadding: EdgeInsets.zero,
                title: const Text('I know the principal and interest split'),
                subtitle: const Text(
                  'From your creditor’s receipt or statement. If unknown, Budgee shows the payment but does not reduce principal.',
                ),
                value: _knownSplit,
                onChanged: _saving
                    ? null
                    : (v) => setState(() => _knownSplit = v),
              ),
              if (_knownSplit) ...[
                TextFormField(
                  controller: _principal,
                  enabled: !_saving,
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  decoration: const InputDecoration(
                    labelText: 'Principal (PHP)',
                  ),
                  validator: _money,
                ),
                TextFormField(
                  controller: _interest,
                  enabled: !_saving,
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  decoration: const InputDecoration(
                    labelText: 'Interest (PHP, optional)',
                  ),
                  validator: (v) => _money(v, optional: true),
                ),
                TextFormField(
                  controller: _fees,
                  enabled: !_saving,
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  decoration: const InputDecoration(
                    labelText: 'Fees (PHP, optional)',
                  ),
                  validator: (v) => _money(v, optional: true),
                ),
              ],
              TextFormField(
                controller: _reference,
                enabled: !_saving,
                maxLength: 100,
                decoration: const InputDecoration(
                  labelText: 'Reference number (optional)',
                  helperText:
                      'Transaction or receipt number from your creditor',
                ),
              ),
              Row(
                children: [
                  OutlinedButton.icon(
                    onPressed: _saving ? null : _pickReceipt,
                    icon: const Icon(Icons.receipt_long_outlined),
                    label: Text(
                      _receipt == null
                          ? 'Attach receipt image'
                          : 'Change receipt',
                    ),
                  ),
                  const SizedBox(width: Space.sm),
                  if (_receipt != null)
                    Expanded(
                      child: Text(
                        _receipt!['fileName'] as String,
                        overflow: TextOverflow.ellipsis,
                      ),
                    ),
                ],
              ),
              Text(
                'JPEG or PNG under 2 MB. Receipts are private to your account.',
                style: Theme.of(context).textTheme.bodySmall,
              ),
              if (_error != null)
                Text(
                  _error!,
                  style: TextStyle(color: Theme.of(context).colorScheme.error),
                ),
              FilledButton(
                onPressed: _saving ? null : _save,
                child: Text(_saving ? 'Saving…' : 'Confirm payment'),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
