import 'package:flutter/material.dart';

import '../debts/end_of_term.dart';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';
import 'record_form.dart';
import 'income_sources_screen.dart';
import '../payments/payment_history_screen.dart';
import '../debts/debt_detail_screen.dart';

class RecordsScreen extends ConsumerStatefulWidget {
  const RecordsScreen(this.kind, {super.key});
  final String kind;
  @override
  ConsumerState<RecordsScreen> createState() => _RecordsState();
}

class _RecordsState extends ConsumerState<RecordsScreen> {
  bool _busy = false;
  String get _path => {
    'income': '/income-events',
    'debt': '/debts',
    'expense': '/obligations',
  }[widget.kind]!;
  Future<void> _confirm(Map<String, dynamic> item) async {
    final today = DateTime.now().toUtc().add(const Duration(hours: 8));
    final amount = TextEditingController(
      text:
          '${(item['amountMinor'] as int) ~/ 100}.${((item['amountMinor'] as int) % 100).toString().padLeft(2, '0')}',
    );
    final receivedOn = TextEditingController(
      text:
          '${today.year.toString().padLeft(4, '0')}-${today.month.toString().padLeft(2, '0')}-${today.day.toString().padLeft(2, '0')}',
    );
    final agreed = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Confirm income received?'),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            const Text(
              'Enter the amount that arrived and the date you received it.',
            ),
            const SizedBox(height: Space.md),
            TextField(
              controller: amount,
              keyboardType: const TextInputType.numberWithOptions(
                decimal: true,
              ),
              decoration: const InputDecoration(
                labelText: 'Actual amount (PHP)',
              ),
            ),
            const SizedBox(height: Space.md),
            DateField(controller: receivedOn, label: 'Received on'),
          ],
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Cancel'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Confirm received'),
          ),
        ],
      ),
    );
    if (agreed != true || !mounted) {
      amount.dispose();
      receivedOn.dispose();
      return;
    }
    setState(() => _busy = true);
    try {
      final actualMinor = parseMinor(amount.text);
      if (DateTime.tryParse(receivedOn.text) == null) {
        throw const ApiFailure('Enter the receipt date as YYYY-MM-DD.');
      }
      await ref.read(apiProvider).write(
        '/income-events/${item['id']}/receive',
        {'actualAmountMinor': actualMinor, 'receivedOn': receivedOn.text},
      );
      if (mounted) refreshFinancials(ref);
    } on ApiFailure catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.message)));
      }
    } on FormatException catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.message)));
      }
    } finally {
      amount.dispose();
      receivedOn.dispose();
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _editIncome(Map<String, dynamic> item) async {
    final amount = TextEditingController(
      text:
          '${(item['amountMinor'] as int) ~/ 100}.${((item['amountMinor'] as int) % 100).toString().padLeft(2, '0')}',
    );
    final expectedOn = TextEditingController(
      text: item['expectedOn'] as String,
    );
    final save = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Edit expected income'),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            TextField(
              controller: amount,
              keyboardType: const TextInputType.numberWithOptions(
                decimal: true,
              ),
              decoration: const InputDecoration(
                labelText: 'Expected amount (PHP)',
              ),
            ),
            const SizedBox(height: Space.md),
            DateField(controller: expectedOn, label: 'Expected date'),
          ],
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Keep'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Save'),
          ),
        ],
      ),
    );
    if (save != true || !mounted) {
      amount.dispose();
      expectedOn.dispose();
      return;
    }
    setState(() => _busy = true);
    try {
      final amountMinor = parseMinor(amount.text);
      if (DateTime.tryParse(expectedOn.text) == null) {
        throw const ApiFailure('Enter the expected date as YYYY-MM-DD.');
      }
      await ref.read(apiProvider).write('/income-events/${item['id']}', {
        'amountMinor': amountMinor,
        'expectedOn': expectedOn.text,
      }, method: 'PUT');
      if (mounted) refreshFinancials(ref);
    } on ApiFailure catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.message)));
      }
    } on FormatException catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.message)));
      }
    } finally {
      amount.dispose();
      expectedOn.dispose();
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _cancelIncome(Map<String, dynamic> item) async {
    final cancel = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Cancel expected income?'),
        content: const Text(
          'This removes the event from future forecasts. Received income history cannot be changed.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Keep'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Cancel income'),
          ),
        ],
      ),
    );
    if (cancel != true || !mounted) return;
    setState(() => _busy = true);
    try {
      await ref
          .read(apiProvider)
          .write('/income-events/${item['id']}', {}, method: 'DELETE');
      if (mounted) refreshFinancials(ref);
    } on ApiFailure catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.message)));
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      title: Text(
        {
          'income': 'Income',
          'debt': 'Debts & loans',
          'expense': 'Expenses',
        }[widget.kind]!,
      ),
      actions: widget.kind == 'income'
          ? [
              IconButton(
                tooltip: 'Manage income sources',
                icon: const Icon(Icons.tune),
                onPressed: () => Navigator.push(
                  context,
                  MaterialPageRoute<void>(
                    builder: (_) => const IncomeSourcesScreen(),
                  ),
                ),
              ),
            ]
          : [
              IconButton(
                tooltip: 'Payment history',
                onPressed: () => Navigator.push(
                  context,
                  MaterialPageRoute<void>(
                    builder: (_) => const PaymentHistoryScreen(),
                  ),
                ),
                icon: const Icon(Icons.history),
              ),
            ],
    ),
    floatingActionButton: FloatingActionButton(
      tooltip: 'Add ${widget.kind}',
      onPressed: _busy
          ? null
          : () => Navigator.push(
              context,
              MaterialPageRoute<void>(builder: (_) => RecordForm(widget.kind)),
            ),
      child: const Icon(Icons.add),
    ),
    body: ref
        .watch(recordsProvider(_path))
        .when(
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (e, s) => ErrorNotice(
            e,
            retry: () => ref.invalidate(recordsProvider(_path)),
          ),
          data: (records) {
            final items = records
                .cast<Map<String, dynamic>>()
                .where(
                  (item) =>
                      widget.kind != 'expense' ||
                      item['debtId'] == null && item['isBill'] != true,
                )
                .toList();
            if (items.isEmpty) {
              final noun = {
                'income': 'expected income',
                'debt': 'debt or loan',
                'expense': 'expense',
              }[widget.kind]!;
              return EmptyState(
                title: 'Start with one item',
                message: 'Add it when you’re ready. Budgee uses it to plan your payments.',
                actionLabel: 'Add your first $noun',
                onAction: _busy
                    ? null
                    : () => Navigator.push(
                        context,
                        MaterialPageRoute<void>(
                          builder: (_) => RecordForm(widget.kind),
                        ),
                      ),
              );
            }
            return ListView.builder(
              padding: const EdgeInsets.fromLTRB(16, 8, 16, 96),
              itemCount: items.length,
              itemBuilder: (context, index) {
                final item = items[index];
                final amount =
                    item[widget.kind == 'debt' ? 'balanceMinor' : 'amountMinor']
                        as int;
                final incomeReceived =
                    widget.kind == 'income' && item['confirmedAt'] != null;
                return Card(
                  child: ListTile(
                    onTap: widget.kind == 'debt'
                        ? () => Navigator.push(
                            context,
                            MaterialPageRoute<void>(
                              builder: (_) => DebtDetailScreen(item),
                            ),
                          )
                        : widget.kind == 'expense' &&
                              item['isCancelled'] != true
                        ? () => Navigator.push(
                            context,
                            MaterialPageRoute<void>(
                              builder: (_) =>
                                  RecordForm(widget.kind, existing: item),
                            ),
                          )
                        : null,
                    title: Text(item['name'] as String),
                    subtitle: Text(
                      style: Theme.of(context).textTheme.bodySmall!
                          .copyWith(fontSize: 13),
                      widget.kind == 'income'
                          ? '${formatDay(item['expectedOn'])} · ${item['confirmedAt'] == null ? 'Expected' : 'Received'}'
                          : widget.kind == 'debt' &&
                                (item['type'] as String? ?? '')
                                        .toLowerCase()
                                        .replaceAll(' ', '') ==
                                    'creditcard' &&
                                item['minimumMinor'] == 0
                          ? 'Card balance · payments follow your card purchases'
                          : widget.kind == 'debt'
                          ? [
                              'Minimum ${formatMinor(item['minimumMinor'] as int)}',
                              ?endOfTermSummary(item),
                            ].join(' · ')
                          : '${formatDay(item['dueOn'])} · ${item['category'] ?? 'Other'} · ${item['isVariable'] == true ? 'Variable estimate' : 'Fixed'}${item['isCancelled'] == true ? ' · Cancelled' : ''}${(item['actualVarianceMinor'] as int? ?? 0) > 0
                                ? ' · Over estimate ${formatMinor(item['actualVarianceMinor'] as int)}'
                                : (item['actualVarianceMinor'] as int? ?? 0) < 0
                                ? ' · Below estimate ${formatMinor(-(item['actualVarianceMinor'] as int))}'
                                : ''}',
                    ),
                    trailing:
                        widget.kind == 'income' && item['confirmedAt'] == null
                        ? Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              TextButton(
                                onPressed: _busy ? null : () => _confirm(item),
                                child: const Text('Received'),
                              ),
                              PopupMenuButton<String>(
                                enabled: !_busy,
                                onSelected: (value) => value == 'edit'
                                    ? _editIncome(item)
                                    : _cancelIncome(item),
                                itemBuilder: (_) => const [
                                  PopupMenuItem(
                                    value: 'edit',
                                    child: Text('Edit expected event'),
                                  ),
                                  PopupMenuItem(
                                    value: 'cancel',
                                    child: Text('Cancel expected event'),
                                  ),
                                ],
                              ),
                            ],
                          )
                        : Text(
                            formatMinor(
                              incomeReceived
                                  ? (item['actualAmountMinor'] as int? ??
                                        amount)
                                  : amount,
                            ),
                          ),
                  ),
                );
              },
            );
          },
        ),
  );
}
