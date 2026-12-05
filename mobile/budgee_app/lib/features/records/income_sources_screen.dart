import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/dates.dart';
import '../../core/theme.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/widgets.dart';

class IncomeSourcesScreen extends ConsumerStatefulWidget {
  const IncomeSourcesScreen({super.key});
  @override
  ConsumerState<IncomeSourcesScreen> createState() => _IncomeSourcesState();
}

class _IncomeSourcesState extends ConsumerState<IncomeSourcesScreen> {
  bool _busy = false;

  String _amountInput(int minor) =>
      '${minor ~/ 100}.${(minor % 100).toString().padLeft(2, '0')}';

  Future<void> _edit(Map<String, dynamic> source) async {
    final name = TextEditingController(text: source['name'] as String);
    final amount = TextEditingController(
      text: _amountInput(source['amountMinor'] as int),
    );
    var payday = source['isPayday'] as bool? ?? true;
    final save = await showDialog<bool>(
      context: context,
      builder: (context) => StatefulBuilder(
        builder: (context, setDialog) => AlertDialog(
          title: const Text('Edit income source'),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              TextField(
                controller: name,
                maxLength: 100,
                decoration: const InputDecoration(labelText: 'Source name'),
              ),
              fieldGap,
              TextField(
                controller: amount,
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                decoration: const InputDecoration(
                  labelText: 'Expected amount (PHP)',
                ),
              ),
              SwitchListTile(
                contentPadding: EdgeInsets.zero,
                title: const Text('This is a payday'),
                subtitle: const Text('Applies to future expected income.'),
                value: payday,
                onChanged: (v) => setDialog(() => payday = v),
              ),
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
      ),
    );
    if (save != true || !mounted) {
      name.dispose();
      amount.dispose();
      return;
    }
    setState(() => _busy = true);
    try {
      await ref.read(apiProvider).write('/income-sources/${source['id']}', {
        'name': name.text.trim(),
        'amountMinor': parseMinor(amount.text),
        'active': true,
        'isPayday': payday,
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
      name.dispose();
      amount.dispose();
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _cancel(Map<String, dynamic> source) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Stop this income source?'),
        content: const Text(
          'Future expected events will be cancelled. Received income history stays unchanged.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Keep source'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Stop source'),
          ),
        ],
      ),
    );
    if (confirmed != true || !mounted) return;
    setState(() => _busy = true);
    try {
      await ref.read(apiProvider).write('/income-sources/${source['id']}', {
        'name': source['name'],
        'amountMinor': source['amountMinor'],
        'active': false,
      }, method: 'PUT');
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
    appBar: AppBar(title: const Text('Income sources')),
    body: ref
        .watch(incomeSourcesProvider)
        .when(
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (error, _) => ErrorNotice(
            error,
            retry: () => ref.invalidate(incomeSourcesProvider),
          ),
          data: (sources) => sources.isEmpty
              ? const EmptyState(
                  title: 'No income sources yet',
                  message: 'Add an income source to get started.',
                )
              : ListView.builder(
                  padding: const EdgeInsets.fromLTRB(16, 8, 16, 24),
                  itemCount: sources.length,
                  itemBuilder: (context, index) {
                    final source = sources[index] as Map<String, dynamic>;
                    final active = source['active'] as bool;
                    return Card(
                      child: ListTile(
                        title: Text(source['name'] as String),
                        subtitle: Text(
                          '${formatMinor(source['amountMinor'] as int)} · ${_frequency(source['frequency'])} from ${formatDay(source['anchorOn'])}\n'
                          '${active ? 'Active' : 'Stopped'}${source['isPayday'] == false ? ' · Not a payday' : ' · Payday'}',
                          style: Theme.of(context).textTheme.bodySmall!
                              .copyWith(fontSize: 13),
                        ),
                        trailing: active
                            ? PopupMenuButton<String>(
                                enabled: !_busy,
                                onSelected: (action) => action == 'edit'
                                    ? _edit(source)
                                    : _cancel(source),
                                itemBuilder: (_) => const [
                                  PopupMenuItem(
                                    value: 'edit',
                                    child: Text('Edit source'),
                                  ),
                                  PopupMenuItem(
                                    value: 'stop',
                                    child: Text('Stop future income'),
                                  ),
                                ],
                              )
                            : Icon(
                                Icons.pause_circle_outline,
                                color: context.colors.onSurfaceVariant,
                              ),
                      ),
                    );
                  },
                ),
        ),
  );
}

/// "SemiMonthly" -> "Twice a month", for display only.
String _frequency(Object? value) => switch ('$value'.toLowerCase()) {
  'once' => 'Once',
  'weekly' => 'Weekly',
  'biweekly' => 'Every 2 weeks',
  'semimonthly' => 'Twice a month',
  'monthly' => 'Monthly',
  'quarterly' => 'Quarterly',
  'yearly' || 'annually' || 'annual' => 'Yearly',
  _ => '$value',
};
