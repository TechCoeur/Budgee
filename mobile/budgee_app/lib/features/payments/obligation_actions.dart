import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';
import '../../core/providers.dart';

class ObligationActions extends ConsumerStatefulWidget {
  const ObligationActions(this.item, {super.key});
  final Map<String, dynamic> item;
  @override
  ConsumerState<ObligationActions> createState() => _ActionsState();
}

class _ActionsState extends ConsumerState<ObligationActions> {
  final _form = GlobalKey<FormState>();
  DateTime _actualDate = DateTime.now().toUtc().add(const Duration(hours: 8));
  String get _actualDateText =>
      '${_actualDate.year.toString().padLeft(4, '0')}-${_actualDate.month.toString().padLeft(2, '0')}-${_actualDate.day.toString().padLeft(2, '0')}';
  late Future<List<Map<String, dynamic>>> _payments;
  Future<Map<String, dynamic>>? _extraGuidance;
  @override
  void initState() {
    super.initState();
    _payments = _loadPayments();
    if (widget.item['kind'] == 'DebtMinimum' && widget.item['debtId'] != null) {
      _extraGuidance = ref
          .read(apiProvider)
          .get('/debts/${widget.item['debtId']}/extra-payment-guidance')
          .then((value) => (value as Map).cast<String, dynamic>());
    }
  }

  Future<List<Map<String, dynamic>>> _loadPayments() async {
    final payments = (await ref.read(recordsProvider('/payments').future))
        .cast<Map<String, dynamic>>();
    final corrections = (await ref.read(
      recordsProvider('/payment-corrections').future,
    )).cast<Map<String, dynamic>>();
    return payments
        .where((p) => p['obligationId'] == widget.item['id'])
        .map((p) {
          final related = corrections
              .where((c) => c['originalPaymentId'] == p['id'])
              .toList();
          return <String, dynamic>{
            ...p,
            'remainingCorrectionMinor':
                (p['amountMinor'] as int) -
                related.fold<int>(
                  0,
                  (sum, c) => sum + (c['amountMinor'] as int),
                ),
            'hasCorrection': related.isNotEmpty,
            'remainingPrincipalMinor': p['principalMinor'] == null
                ? null
                : (p['principalMinor'] as int) -
                      related.fold<int>(
                        0,
                        (sum, c) => sum + (c['principalMinor'] as int? ?? 0),
                      ),
          };
        })
        .where((p) => (p['remainingCorrectionMinor'] as int) > 0)
        .toList();
  }

  Future<void> _correct(Map<String, dynamic> payment) async {
    final reason = TextEditingController();
    final amount = TextEditingController(
      text: ((payment['remainingCorrectionMinor'] as int) / 100)
          .toStringAsFixed(2),
    );
    final principal = TextEditingController(
      text: payment['remainingPrincipalMinor'] == null
          ? ''
          : ((payment['remainingPrincipalMinor'] as int) / 100).toStringAsFixed(
              2,
            ),
    );
    var kind = payment['hasCorrection'] == true ? 'Refund' : 'Reversal';
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (context) => StatefulBuilder(
        builder: (context, update) => AlertDialog(
          title: const Text('Correct this payment'),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              DropdownButtonFormField<String>(
                isExpanded: true,
                style: Theme.of(context).textTheme.bodyLarge,
                initialValue: kind,
                decoration: const InputDecoration(labelText: 'Correction'),
                items:
                    (payment['hasCorrection'] == true
                            ? ['Refund', 'Adjustment']
                            : ['Reversal', 'Refund', 'Adjustment'])
                        .map(
                          (value) => DropdownMenuItem(
                            value: value,
                            child: Text(
                              value,
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                            ),
                          ),
                        )
                        .toList(),
                onChanged: (value) => update(() => kind = value!),
              ),
              if (kind != 'Reversal')
                TextField(
                  controller: amount,
                  decoration: const InputDecoration(
                    labelText: 'Amount to restore (PHP)',
                  ),
                ),
              if (kind != 'Reversal' && payment['principalMinor'] != null)
                TextField(
                  controller: principal,
                  decoration: const InputDecoration(
                    labelText: 'Principal to restore (PHP)',
                  ),
                ),
              TextField(
                controller: reason,
                decoration: const InputDecoration(
                  labelText: 'Reason for correction',
                ),
              ),
            ],
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context, false),
              child: const Text('Cancel'),
            ),
            FilledButton(
              onPressed: () => Navigator.pop(context, true),
              child: const Text('Record correction'),
            ),
          ],
        ),
      ),
    );
    if (confirmed != true || !mounted) {
      reason.dispose();
      amount.dispose();
      principal.dispose();
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(apiProvider).write(
        '/payments/${payment['id']}/${kind == 'Reversal' ? 'reverse' : 'correct'}',
        {
          'reason': reason.text.trim(),
          if (kind != 'Reversal') ...{
            'kind': kind,
            'amountMinor': parseMinor(amount.text),
            'principalMinor': payment['principalMinor'] == null
                ? null
                : parseMinor(principal.text),
          },
        },
      );
      if (mounted) {
        refreshFinancials(ref);
        setState(() => _payments = _loadPayments());
      }
    } on ApiFailure catch (e) {
      if (mounted) setState(() => _error = e.message);
    } on FormatException catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      reason.dispose();
      amount.dispose();
      principal.dispose();
      if (mounted) setState(() => _busy = false);
    }
  }

  late final _amount = TextEditingController(
    text:
        '${(widget.item['amountMinor'] as int).abs() ~/ 100}.${((widget.item['amountMinor'] as int).abs() % 100).toString().padLeft(2, '0')}',
  );
  final _principal = TextEditingController(),
      _interest = TextEditingController(),
      _fees = TextEditingController(),
      _reason = TextEditingController();
  bool _unknownAllocation = false, _reportedActual = false;
  bool _busy = false;
  String? _error;
  @override
  void dispose() {
    _amount.dispose();
    _principal.dispose();
    _interest.dispose();
    _fees.dispose();
    _reason.dispose();
    super.dispose();
  }

  Future<void> _save(
    bool payment, {
    bool release = false,
    bool extra = false,
  }) async {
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
      final path = extra
          ? '/debts/${widget.item['debtId']}/extra-payment'
          : '/obligations/${widget.item['id']}/${payment ? 'pay' : 'reservation'}';
      await ref.read(apiProvider).write(path, {
        'amountMinor': release ? 0 : parseMinor(_amount.text),
        if (payment) 'actualOn': _actualDateText,
        if (payment && widget.item['kind'] == 'DebtMinimum') ...{
          'allocationUnknown': _unknownAllocation,
          if (!_unknownAllocation)
            'principalMinor': parseMinor(_principal.text),
          if (!_unknownAllocation)
            'interestMinor': _interest.text.trim().isEmpty
                ? 0
                : parseMinor(_interest.text),
          if (!_unknownAllocation)
            'feesMinor': _fees.text.trim().isEmpty ? 0 : parseMinor(_fees.text),
        },
        if (payment && widget.item['kind'] != 'DebtMinimum') ...{
          'reportedActual': _reportedActual,
          if (_reportedActual) 'reason': _reason.text.trim(),
        },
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
      padding: const EdgeInsets.all(Space.lg),
      child: Form(
        key: _form,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: Space.md,
          children: [
            if (widget.item['amountMinor'] != 0) ...[
              SectionCard(
                children: [
                  Text(
                    '${formatMinor((widget.item['amountMinor'] as int).abs())} remaining',
                    style: Theme.of(context).textTheme.headlineSmall,
                  ),
                  const SizedBox(height: Space.xs),
                  Text('Due ${formatDay(widget.item['on'])}'),
                  const SizedBox(height: Space.sm),
                  Text(
                    'Reserved: ${formatMinor(widget.item['reservedMinor'] as int? ?? 0)}. Reserving money is a virtual allocation for this item.',
                    style: Theme.of(context).textTheme.bodySmall,
                  ),
                ],
              ),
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
              OutlinedButton.icon(
                icon: const Icon(Icons.calendar_today_outlined, size: 18),
                onPressed: _busy
                    ? null
                    : () async {
                        final today = DateTime.now().toUtc().add(
                          const Duration(hours: 8),
                        );
                        final chosen = await showDatePicker(
                          context: context,
                          initialDate: _actualDate,
                          firstDate: DateTime(2000),
                          lastDate: DateTime(
                            today.year,
                            today.month,
                            today.day,
                          ),
                        );
                        if (chosen != null && mounted) {
                          setState(() => _actualDate = chosen);
                        }
                      },
                label: Text('Paid on ${formatDay(_actualDateText)}'),
              ),
              if (widget.item['kind'] == 'DebtMinimum') ...[
                SwitchListTile(
                  contentPadding: EdgeInsets.zero,
                  title: const Text('Creditor allocation unknown'),
                  value: _unknownAllocation,
                  onChanged: _busy
                      ? null
                      : (v) => setState(() => _unknownAllocation = v),
                ),
                if (!_unknownAllocation) ...[
                  TextFormField(
                    controller: _principal,
                    decoration: const InputDecoration(
                      labelText: 'Principal paid (PHP)',
                    ),
                    keyboardType: const TextInputType.numberWithOptions(
                      decimal: true,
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
                  TextFormField(
                    controller: _interest,
                    decoration: const InputDecoration(
                      labelText: 'Interest paid (PHP)',
                    ),
                    keyboardType: const TextInputType.numberWithOptions(
                      decimal: true,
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
                  TextFormField(
                    controller: _fees,
                    decoration: const InputDecoration(
                      labelText: 'Fees paid (PHP)',
                    ),
                    keyboardType: const TextInputType.numberWithOptions(
                      decimal: true,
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
                ],
              ] else ...[
                SwitchListTile(
                  contentPadding: EdgeInsets.zero,
                  title: const Text('This is the final actual expense amount'),
                  value: _reportedActual,
                  onChanged: _busy
                      ? null
                      : (v) => setState(() => _reportedActual = v),
                ),
                if (_reportedActual)
                  TextFormField(
                    controller: _reason,
                    decoration: const InputDecoration(
                      labelText: 'Reason for actual amount',
                    ),
                    validator: (v) => (v?.trim().isNotEmpty ?? false)
                        ? null
                        : 'Enter a reason.',
                  ),
              ],
              if (_error != null)
                Text(
                  _error!,
                  style: TextStyle(color: Theme.of(context).colorScheme.error),
                ),
              FilledButton(
                onPressed: _busy ? null : () => _save(true),
                child: const Text('Record payment made'),
              ),
              if (widget.item['kind'] == 'DebtMinimum' &&
                  widget.item['debtId'] != null)
                FutureBuilder<Map<String, dynamic>>(
                  future: _extraGuidance,
                  builder: (context, snapshot) {
                    if (!snapshot.hasData) return const SizedBox.shrink();
                    final suggested =
                        snapshot.data!['suggestedExtraRepaymentMinor'] as int;
                    final through = snapshot.data!['horizonEnd'];
                    return Text(
                      suggested > 0
                          ? 'Optional extra repayment: up to ${formatMinor(suggested)} after protected commitments'
                                '${through == null ? '' : ' through ${formatDay(through)}'}.'
                          : 'No extra repayment suggested while planned commitments need protection.',
                      style: Theme.of(context).textTheme.bodySmall,
                    );
                  },
                ),
              if (widget.item['kind'] == 'DebtMinimum' &&
                  widget.item['debtId'] != null)
                TextButton(
                  onPressed: _busy ? null : () => _save(true, extra: true),
                  child: const Text('Record extra debt repayment'),
                ),
              const Divider(),
              OutlinedButton(
                onPressed: _busy ? null : () => _save(false),
                child: const Text('Reserve this amount'),
              ),
              TextButton(
                onPressed: _busy ? null : () => _save(false, release: true),
                child: const Text('Release reservation'),
              ),
            ],
            FutureBuilder<List<Map<String, dynamic>>>(
              future: _payments,
              builder: (context, snapshot) => Column(
                children: [
                  for (final payment
                      in snapshot.data ?? <Map<String, dynamic>>[])
                    ListTile(
                      title: Text(
                        'Paid ${formatMinor(payment['amountMinor'] as int)}',
                      ),
                      subtitle: Text(formatDay(payment['actualOn'] ?? '')),
                      trailing: TextButton(
                        onPressed: _busy ? null : () => _correct(payment),
                        child: const Text('Correct'),
                      ),
                    ),
                ],
              ),
            ),
          ],
        ),
      ),
    ),
  );
}
