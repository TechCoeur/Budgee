import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/widgets.dart';
import 'record_form.dart';
import '../payments/payment_history_screen.dart';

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
    final agreed = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Confirm income received?'),
        content: Text(
          'Only confirm ${formatMinor(item['amountMinor'] as int)} after it has actually arrived.',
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
    if (agreed != true || !mounted) return;
    setState(() => _busy = true);
    try {
      await ref
          .read(apiProvider)
          .write('/income-events/${item['id']}/confirm', {});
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
          ? null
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
                  (item) => widget.kind != 'expense' || item['debtId'] == null,
                )
                .toList();
            if (items.isEmpty) {
              return const Center(
                child: Text('Start with one item. Add it when you’re ready.'),
              );
            }
            return ListView.builder(
              padding: const EdgeInsets.only(bottom: 90),
              itemCount: items.length,
              itemBuilder: (context, index) {
                final item = items[index];
                final amount =
                    item[widget.kind == 'debt' ? 'balanceMinor' : 'amountMinor']
                        as int;
                return ListTile(
                  onTap:
                      (widget.kind == 'expense' &&
                              item['isCancelled'] != true) ||
                          widget.kind == 'debt'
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
                    widget.kind == 'income'
                        ? '${item['expectedOn']} · ${item['confirmedAt'] == null ? 'Expected' : 'Received'}'
                        : widget.kind == 'debt'
                        ? 'Minimum ${formatMinor(item['minimumMinor'] as int)}'
                        : '${item['dueOn']} · ${item['category'] ?? 'Other'} · ${item['isVariable'] == true ? 'Variable estimate' : 'Fixed'}${item['isCancelled'] == true ? ' · Cancelled' : ''}${(item['actualVarianceMinor'] as int? ?? 0) > 0
                              ? ' · Over estimate ${formatMinor(item['actualVarianceMinor'] as int)}'
                              : (item['actualVarianceMinor'] as int? ?? 0) < 0
                              ? ' · Below estimate ${formatMinor(-(item['actualVarianceMinor'] as int))}'
                              : ''}',
                  ),
                  trailing:
                      widget.kind == 'income' && item['confirmedAt'] == null
                      ? TextButton(
                          onPressed: _busy ? null : () => _confirm(item),
                          child: const Text('Received'),
                        )
                      : Text(formatMinor(amount)),
                );
              },
            );
          },
        ),
  );
}
