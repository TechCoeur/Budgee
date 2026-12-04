import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/widgets.dart';

final cardSummariesProvider = FutureProvider.autoDispose<List<dynamic>>(
  (ref) async => await ref.watch(apiProvider).get('/cards') as List<dynamic>,
);

class CardsScreen extends ConsumerWidget {
  const CardsScreen({super.key});

  Future<void> _addCard(BuildContext context, WidgetRef ref) async {
    final name = TextEditingController();
    final institution = TextEditingController();
    final lastFour = TextEditingController();
    final cap = TextEditingController();
    final creditLimit = TextEditingController();
    final cutoff = TextEditingController(text: '15');
    final due = TextEditingController(text: '5');
    final warning = TextEditingController(text: '80');
    var kind = 0;
    var period = 0;
    String? debtId;
    ModalRoute<dynamic>? dialogRoute;
    try {
      final debts = await ref.read(recordsProvider('/debts').future);
      if (!context.mounted) return;
      final creditDebts = debts
          .cast<Map<String, dynamic>>()
          .where(
            (d) =>
                (d['type'] as String).toLowerCase().replaceAll(' ', '') ==
                'creditcard',
          )
          .toList();
      final saved = await showDialog<bool>(
        context: context,
        builder: (dialog) {
          dialogRoute = ModalRoute.of(dialog);
          return StatefulBuilder(
            builder: (context, setDialog) => AlertDialog(
              title: const Text('Add spending guardrail'),
              content: SizedBox(
                width: 420,
                child: SingleChildScrollView(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      const Text(
                        'Manually entered activity only. Budgee cannot see bank transactions.',
                      ),
                      DropdownButtonFormField<int>(
                        initialValue: kind,
                        decoration: const InputDecoration(
                          labelText: 'Card type',
                        ),
                        items: const [
                          DropdownMenuItem(value: 0, child: Text('Credit')),
                          DropdownMenuItem(value: 1, child: Text('Debit')),
                        ],
                        onChanged: (v) => setDialog(() {
                          kind = v!;
                          period = kind == 0 ? 0 : 2;
                        }),
                      ),
                      TextField(
                        controller: name,
                        decoration: const InputDecoration(
                          labelText: 'Card nickname',
                        ),
                      ),
                      TextField(
                        controller: institution,
                        decoration: const InputDecoration(
                          labelText: 'Bank or institution',
                        ),
                      ),
                      TextField(
                        controller: lastFour,
                        maxLength: 4,
                        keyboardType: TextInputType.number,
                        decoration: const InputDecoration(
                          labelText: 'Last four digits (optional)',
                        ),
                      ),
                      if (kind == 0) ...[
                        DropdownButtonFormField<String>(
                          initialValue: debtId,
                          decoration: const InputDecoration(
                            labelText: 'Existing credit card debt',
                          ),
                          items: creditDebts
                              .map(
                                (d) => DropdownMenuItem(
                                  value: d['id'] as String,
                                  child: Text(d['name'] as String),
                                ),
                              )
                              .toList(),
                          onChanged: (v) => setDialog(() => debtId = v),
                        ),
                        TextField(
                          controller: cutoff,
                          keyboardType: TextInputType.number,
                          decoration: const InputDecoration(
                            labelText: 'Statement cutoff day (1–31)',
                          ),
                        ),
                        TextField(
                          controller: due,
                          keyboardType: TextInputType.number,
                          decoration: const InputDecoration(
                            labelText: 'Payment due day (1–31)',
                          ),
                        ),
                        TextField(
                          controller: creditLimit,
                          keyboardType: const TextInputType.numberWithOptions(
                            decimal: true,
                          ),
                          decoration: const InputDecoration(
                            labelText: 'Bank credit limit (PHP, optional)',
                          ),
                        ),
                      ] else
                        DropdownButtonFormField<int>(
                          initialValue: period,
                          decoration: const InputDecoration(
                            labelText: 'Spending period',
                          ),
                          items: const [
                            DropdownMenuItem(value: 1, child: Text('Weekly')),
                            DropdownMenuItem(value: 2, child: Text('Monthly')),
                          ],
                          onChanged: (v) => setDialog(() => period = v!),
                        ),
                      TextField(
                        controller: cap,
                        keyboardType: const TextInputType.numberWithOptions(
                          decimal: true,
                        ),
                        decoration: const InputDecoration(
                          labelText: 'Personal spending cap (PHP)',
                        ),
                      ),
                      TextField(
                        controller: warning,
                        keyboardType: TextInputType.number,
                        decoration: const InputDecoration(
                          labelText: 'Early warning at %',
                        ),
                      ),
                    ],
                  ),
                ),
              ),
              actions: [
                TextButton(
                  onPressed: () => Navigator.pop(dialog, false),
                  child: const Text('Cancel'),
                ),
                FilledButton(
                  onPressed: () => Navigator.pop(dialog, true),
                  child: const Text('Save'),
                ),
              ],
            ),
          );
        },
      );
      if (saved != true) return;
      if (kind == 0 && debtId == null) {
        throw const ApiFailure('Create and select a credit card debt first.');
      }
      await ref.read(apiProvider).write('/cards', {
        'name': name.text,
        'institution': institution.text,
        'lastFour': lastFour.text.isEmpty ? null : lastFour.text,
        'kind': kind == 0 ? 'Credit' : 'Debit',
        'debtId': kind == 0 ? debtId : null,
        'period': ['StatementCycle', 'Weekly', 'Monthly'][period],
        'cutoffDay': kind == 0 ? int.parse(cutoff.text) : null,
        'dueDay': kind == 0 ? int.parse(due.text) : null,
        'capMinor': parseMinor(cap.text),
        'creditLimitMinor': kind == 0 && creditLimit.text.trim().isNotEmpty
            ? parseMinor(creditLimit.text)
            : null,
        'warningPercent': int.parse(warning.text),
        'alertsEnabled': true,
      });
      ref.invalidate(cardSummariesProvider);
    } on ApiFailure catch (e) {
      if (context.mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.message)));
      }
    } on FormatException {
      if (context.mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text('Check the amount and numeric dates.')),
        );
      }
    } finally {
      await dialogRoute?.completed;
      for (final field in [
        name,
        institution,
        lastFour,
        cap,
        creditLimit,
        cutoff,
        due,
        warning,
      ]) {
        field.dispose();
      }
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) => Scaffold(
    appBar: AppBar(
      title: const Text('Card spending'),
      actions: [
        IconButton(
          tooltip: 'Refresh cards',
          onPressed: () => ref.invalidate(cardSummariesProvider),
          icon: const Icon(Icons.refresh),
        ),
      ],
    ),
    floatingActionButton: FloatingActionButton.extended(
      onPressed: () => _addCard(context, ref),
      icon: const Icon(Icons.add),
      label: const Text('Add card'),
    ),
    body: ref
        .watch(cardSummariesProvider)
        .when(
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (e, _) => ErrorNotice(
            e,
            retry: () => ref.invalidate(cardSummariesProvider),
          ),
          data: (cards) => ListView(
            padding: const EdgeInsets.all(16),
            children: [
              const Text(
                'Budgee totals reflect your entries, which may differ from your bank. A personal cap does not block a payment.',
              ),
              if (cards.isEmpty)
                const Padding(
                  padding: EdgeInsets.all(24),
                  child: Text('Add a card to set a personal spending cap.'),
                ),
              for (final item in cards.cast<Map<String, dynamic>>())
                _CardTile(item),
            ],
          ),
        ),
  );
}

class _CardTile extends ConsumerWidget {
  const _CardTile(this.summary);
  final Map<String, dynamic> summary;
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final card = summary['card'] as Map<String, dynamic>;
    final credit = card['kind'] == 'Credit';
    final warning = summary['warning'] as String;
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            ListTile(
              title: Text(card['name'] as String),
              subtitle: Text(
                '${card['institution']} · ${credit ? 'Credit' : 'Debit'}${card['lastFour'] == null ? '' : ' · ••••${card['lastFour']}'}',
              ),
              trailing: IconButton(
                tooltip: 'Add transaction',
                icon: const Icon(Icons.add_circle_outline),
                onPressed: () => _addEntry(context, ref, card),
              ),
            ),
            Text(
              '${formatMinor(summary['spentMinor'] as int)} spent of ${formatMinor(card['capMinor'] as int)} · ${formatMinor(summary['remainingMinor'] as int)} left',
            ),
            const SizedBox(height: 6),
            Text(
              '${summary['periodStart']} to ${summary['periodEnd']} · Last updated ${card['updatedAt']}',
            ),
            if (warning == 'near' || warning == 'limit')
              Padding(
                padding: const EdgeInsets.only(top: 8),
                child: Text(
                  warning == 'limit'
                      ? 'Personal spending cap reached'
                      : 'Approaching your personal spending cap',
                  style: TextStyle(
                    color: Theme.of(context).colorScheme.error,
                    fontWeight: FontWeight.bold,
                  ),
                ),
              ),
            if (credit)
              Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    'Outstanding: ${formatMinor(summary['outstandingMinor'] as int)}',
                  ),
                  if (summary['availableCreditMinor'] != null)
                    Text(
                      'Estimated available credit: ${formatMinor(summary['availableCreditMinor'] as int)}',
                    ),
                  Text(
                    'Next cutoff: ${summary['periodEnd']} · ${summary['nextPaymentDueOn'] == null ? 'No upcoming payment recorded' : 'Next recorded payment: ${summary['nextPaymentDueOn']}'}',
                  ),
                ],
              )
            else
              Text(
                'Recorded wallet: ${formatMinor(summary['recordedCashMinor'] as int)} · Safe to spend: ${formatMinor(summary['safeToSpendMinor'] as int)}',
              ),
            TextButton(
              onPressed: () => _settings(context, ref, card),
              child: const Text('Edit cap and warning'),
            ),
            TextButton(
              onPressed: () => Navigator.push(
                context,
                MaterialPageRoute<void>(builder: (_) => _CardHistory(card)),
              ),
              child: const Text('View activity and corrections'),
            ),
          ],
        ),
      ),
    );
  }

  Future<void> _settings(
    BuildContext context,
    WidgetRef ref,
    Map<String, dynamic> card,
  ) async {
    final cap = TextEditingController(
      text: ((card['capMinor'] as int) / 100).toStringAsFixed(2),
    );
    final warning = TextEditingController(text: '${card['warningPercent']}');
    var enabled = card['alertsEnabled'] as bool;
    ModalRoute<dynamic>? dialogRoute;
    try {
      final saved = await showDialog<bool>(
        context: context,
        builder: (dialog) {
          dialogRoute = ModalRoute.of(dialog);
          return StatefulBuilder(
            builder: (context, setDialog) => AlertDialog(
              title: const Text('Personal spending guardrail'),
              content: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  TextField(
                    controller: cap,
                    keyboardType: const TextInputType.numberWithOptions(
                      decimal: true,
                    ),
                    decoration: const InputDecoration(
                      labelText: 'Spending cap (PHP)',
                    ),
                  ),
                  TextField(
                    controller: warning,
                    keyboardType: TextInputType.number,
                    decoration: const InputDecoration(
                      labelText: 'Early warning at %',
                    ),
                  ),
                  SwitchListTile(
                    title: const Text('Show early warnings'),
                    value: enabled,
                    onChanged: (value) => setDialog(() => enabled = value),
                  ),
                ],
              ),
              actions: [
                TextButton(
                  onPressed: () => Navigator.pop(dialog, false),
                  child: const Text('Cancel'),
                ),
                FilledButton(
                  onPressed: () => Navigator.pop(dialog, true),
                  child: const Text('Save'),
                ),
              ],
            ),
          );
        },
      );
      if (saved != true) return;
      await ref.read(apiProvider).write('/cards/${card['id']}', {
        'name': card['name'],
        'institution': card['institution'],
        'lastFour': card['lastFour'],
        'kind': card['kind'],
        'debtId': card['debtId'],
        'period': card['period'],
        'cutoffDay': card['cutoffDay'],
        'dueDay': card['dueDay'],
        'capMinor': parseMinor(cap.text),
        'creditLimitMinor': card['creditLimitMinor'],
        'warningPercent': int.parse(warning.text),
        'alertsEnabled': enabled,
      }, method: 'PUT');
      ref.invalidate(cardSummariesProvider);
    } on ApiFailure catch (e) {
      if (context.mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.message)));
      }
    } on FormatException {
      if (context.mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(
            content: Text('Check the cap and warning percentage.'),
          ),
        );
      }
    } finally {
      await dialogRoute?.completed;
      cap.dispose();
      warning.dispose();
    }
  }

  Future<void> _addEntry(
    BuildContext context,
    WidgetRef ref,
    Map<String, dynamic> card,
  ) async {
    final amount = TextEditingController();
    final note = TextEditingController();
    final now = DateTime.now().toUtc().add(const Duration(hours: 8));
    final date = TextEditingController(
      text:
          '${now.year}-${now.month.toString().padLeft(2, '0')}-${now.day.toString().padLeft(2, '0')}',
    );
    final credit = card['kind'] == 'Credit';
    var kind = 0;
    ModalRoute<dynamic>? dialogRoute;
    try {
      final saved = await showDialog<bool>(
        context: context,
        builder: (dialog) {
          dialogRoute = ModalRoute.of(dialog);
          return StatefulBuilder(
            builder: (context, setDialog) => AlertDialog(
              title: Text('Record ${card['name']} activity'),
              content: SizedBox(
                width: 380,
                child: SingleChildScrollView(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      DropdownButtonFormField<int>(
                        initialValue: kind,
                        decoration: const InputDecoration(
                          labelText: 'Activity',
                        ),
                        items: [
                          const DropdownMenuItem(
                            value: 0,
                            child: Text('Purchase'),
                          ),
                          if (!credit)
                            const DropdownMenuItem(
                              value: 4,
                              child: Text('Debit deposit'),
                            ),
                          if (!credit)
                            const DropdownMenuItem(
                              value: 5,
                              child: Text('Debit withdrawal'),
                            ),
                        ],
                        onChanged: (v) => setDialog(() => kind = v!),
                      ),
                      TextField(
                        controller: amount,
                        keyboardType: const TextInputType.numberWithOptions(
                          decimal: true,
                        ),
                        decoration: const InputDecoration(
                          labelText: 'Amount (PHP)',
                        ),
                      ),
                      TextField(
                        controller: date,
                        decoration: const InputDecoration(
                          labelText: 'Date (YYYY-MM-DD)',
                        ),
                      ),
                      TextField(
                        controller: note,
                        decoration: const InputDecoration(
                          labelText: 'Note (optional)',
                        ),
                      ),
                    ],
                  ),
                ),
              ),
              actions: [
                TextButton(
                  onPressed: () => Navigator.pop(dialog, false),
                  child: const Text('Cancel'),
                ),
                FilledButton(
                  onPressed: () => Navigator.pop(dialog, true),
                  child: const Text('Record'),
                ),
              ],
            ),
          );
        },
      );
      if (saved != true) return;
      final parsedDate = DateTime.tryParse(date.text);
      if (parsedDate == null || date.text.length != 10) {
        throw const ApiFailure('Enter a valid date as YYYY-MM-DD.');
      }
      await ref.read(apiProvider).write('/cards/${card['id']}/entries', {
        'kind': {0: 'Purchase', 4: 'DebitDeposit', 5: 'DebitWithdrawal'}[kind],
        'amountMinor': parseMinor(amount.text),
        'actualOn': date.text,
        'note': note.text,
      });
      ref.invalidate(cardSummariesProvider);
      refreshFinancials(ref);
    } on ApiFailure catch (e) {
      if (context.mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.message)));
      }
    } on FormatException {
      if (context.mounted) {
        ScaffoldMessenger.of(
          context,
        ).showSnackBar(const SnackBar(content: Text('Enter a valid amount.')));
      }
    } finally {
      await dialogRoute?.completed;
      amount.dispose();
      note.dispose();
      date.dispose();
    }
  }
}

class _CardHistory extends ConsumerStatefulWidget {
  const _CardHistory(this.card);
  final Map<String, dynamic> card;
  @override
  ConsumerState<_CardHistory> createState() => _CardHistoryState();
}

class _CardHistoryState extends ConsumerState<_CardHistory> {
  late Future<List<dynamic>> entries = _load();
  Future<List<dynamic>> _load() async =>
      await ref.read(apiProvider).get('/cards/${widget.card['id']}/entries')
          as List<dynamic>;

  Future<void> _linkPayment() async {
    try {
      final payments = (await ref.read(recordsProvider('/payments').future))
          .cast<Map<String, dynamic>>();
      final obligations = (await ref.read(
        recordsProvider('/obligations').future,
      )).cast<Map<String, dynamic>>();
      final byId = {for (final o in obligations) o['id'] as String: o};
      final credit = widget.card['kind'] == 'Credit';
      final eligible = payments.where((p) {
        final obligation = byId[p['obligationId']];
        return obligation != null &&
            (credit
                ? obligation['debtId'] == widget.card['debtId']
                : obligation['debtId'] == null);
      }).toList();
      if (!mounted) return;
      if (eligible.isEmpty) {
        throw const ApiFailure(
          'No matching confirmed payment found. Record it in Debts or Expenses first.',
        );
      }
      String? selected;
      final saved = await showDialog<bool>(
        context: context,
        builder: (dialog) => StatefulBuilder(
          builder: (context, setDialog) => AlertDialog(
            title: Text(credit ? 'Link credit payment' : 'Link paid expense'),
            content: SizedBox(
              width: 400,
              child: DropdownButtonFormField<String>(
                initialValue: selected,
                isExpanded: true,
                decoration: const InputDecoration(
                  labelText: 'Confirmed payment',
                ),
                items: eligible
                    .map(
                      (p) => DropdownMenuItem<String>(
                        value: p['id'] as String,
                        child: Text(
                          '${byId[p['obligationId']]?['name']} · ${p['actualOn']} · ${formatMinor(p['amountMinor'] as int)}',
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                    )
                    .toList(),
                onChanged: (value) => setDialog(() => selected = value),
              ),
            ),
            actions: [
              TextButton(
                onPressed: () => Navigator.pop(dialog, false),
                child: const Text('Cancel'),
              ),
              FilledButton(
                onPressed: () => Navigator.pop(dialog, true),
                child: const Text('Link'),
              ),
            ],
          ),
        ),
      );
      if (saved != true || selected == null) return;
      final payment = eligible.singleWhere((p) => p['id'] == selected);
      await ref.read(apiProvider).write('/cards/${widget.card['id']}/entries', {
        'kind': credit ? 'CreditPayment' : 'Purchase',
        'amountMinor': payment['amountMinor'],
        'actualOn': payment['actualOn'],
        'paymentId': selected,
        'note': 'Linked confirmed payment',
      });
      ref.invalidate(cardSummariesProvider);
      refreshFinancials(ref);
      if (mounted) setState(() => entries = _load());
    } on ApiFailure catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.message)));
      }
    }
  }

  Future<void> _change(Map<String, dynamic> entry, bool refund) async {
    final input = TextEditingController();
    ModalRoute<dynamic>? dialogRoute;
    try {
      final confirmed = await showDialog<bool>(
        context: context,
        builder: (dialog) {
          dialogRoute = ModalRoute.of(dialog);
          return AlertDialog(
            title: Text(refund ? 'Record refund' : 'Reverse entry'),
            content: TextField(
              controller: input,
              keyboardType: refund
                  ? const TextInputType.numberWithOptions(decimal: true)
                  : TextInputType.text,
              decoration: InputDecoration(
                labelText: refund
                    ? 'Refund amount (PHP)'
                    : 'Reason for correction',
              ),
            ),
            actions: [
              TextButton(
                onPressed: () => Navigator.pop(dialog, false),
                child: const Text('Cancel'),
              ),
              FilledButton(
                onPressed: () => Navigator.pop(dialog, true),
                child: const Text('Confirm'),
              ),
            ],
          );
        },
      );
      if (confirmed != true) return;
      if (refund) {
        final today = DateTime.now().toUtc().add(const Duration(hours: 8));
        final date =
            '${today.year}-${today.month.toString().padLeft(2, '0')}-${today.day.toString().padLeft(2, '0')}';
        await ref.read(apiProvider).write(
          '/cards/${widget.card['id']}/entries',
          {
            'kind': 'Refund',
            'amountMinor': parseMinor(input.text),
            'actualOn': date,
            'originalEntryId': entry['id'],
            'note': 'Refund',
          },
        );
      } else {
        await ref.read(apiProvider).write(
          '/card-entries/${entry['id']}/correct',
          {'reason': input.text},
        );
      }
      ref.invalidate(cardSummariesProvider);
      refreshFinancials(ref);
      if (mounted) setState(() => entries = _load());
    } on ApiFailure catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.message)));
      }
    } on FormatException {
      if (mounted) {
        ScaffoldMessenger.of(
          context,
        ).showSnackBar(const SnackBar(content: Text('Enter a valid amount.')));
      }
    } finally {
      await dialogRoute?.completed;
      input.dispose();
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: Text(widget.card['name'] as String)),
    body: FutureBuilder<List<dynamic>>(
      future: entries,
      builder: (context, snapshot) {
        if (snapshot.hasError) {
          return ErrorNotice(
            snapshot.error!,
            retry: () => setState(() => entries = _load()),
          );
        }
        if (!snapshot.hasData) {
          return const Center(child: CircularProgressIndicator());
        }
        final items = snapshot.data!.cast<Map<String, dynamic>>();
        return ListView(
          children: [
            const ListTile(
              title: Text('Card activity'),
              subtitle: Text(
                'Link an existing payment to avoid deducting cash twice.',
              ),
            ),
            ListTile(
              leading: const Icon(Icons.link),
              title: const Text('Link a confirmed payment'),
              onTap: _linkPayment,
            ),
            for (final entry in items)
              ListTile(
                title: Text(
                  (entry['kind'] as String).replaceAllMapped(
                    RegExp(r'([a-z])([A-Z])'),
                    (m) => '${m[1]} ${m[2]}',
                  ),
                ),
                subtitle: Text(
                  entry['paymentId'] == null
                      ? '${entry['actualOn']} · ${entry['note']}'
                      : '${entry['actualOn']} · Linked payment; correct in Debts or Expenses',
                ),
                trailing: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Text(formatMinor(entry['amountMinor'] as int)),
                    if (entry['kind'] == 'Purchase' &&
                        entry['paymentId'] == null)
                      IconButton(
                        tooltip: 'Refund purchase',
                        icon: const Icon(Icons.undo),
                        onPressed: () => _change(entry, true),
                      ),
                    if (entry['paymentId'] == null &&
                        entry['kind'] != 'Correction' &&
                        entry['kind'] != 'CreditPayment')
                      IconButton(
                        tooltip: 'Reverse entry',
                        icon: const Icon(Icons.edit_outlined),
                        onPressed: () => _change(entry, false),
                      ),
                  ],
                ),
              ),
          ],
        );
      },
    ),
  );
}
