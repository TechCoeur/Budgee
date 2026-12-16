import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';
import '../payments/obligation_actions.dart';

/// BG-62 categories, in the order the API validates them.
const billCategories = [
  'Utilities',
  'Rent or mortgage',
  'Internet and phone',
  'Insurance',
  'School',
  'Subscriptions',
  'Other',
];

IconData billIcon(String? category) => switch (category) {
  'Utilities' => Icons.bolt_outlined,
  'Rent or mortgage' => Icons.home_outlined,
  'Internet and phone' => Icons.wifi,
  'Insurance' => Icons.health_and_safety_outlined,
  'School' => Icons.school_outlined,
  'Subscriptions' => Icons.subscriptions_outlined,
  _ => Icons.receipt_long_outlined,
};

final billsProvider = FutureProvider.autoDispose<List<dynamic>>(
  (ref) async => await ref.watch(apiProvider).get('/bills') as List<dynamic>,
);

/// What sets a bill apart from a debt or a loan, shown wherever bills are added.
const billDistinction =
    'Bills are regular payments for home, family or work, like utilities, rent, '
    'tuition or subscriptions. They have no balance to pay down. Money you '
    'borrowed goes under Debts & loans instead.';

class BillsScreen extends ConsumerWidget {
  const BillsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final bills = ref.watch(billsProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Bills & obligations')),
      floatingActionButton: FloatingActionButton.extended(
        onPressed: () async {
          await Navigator.push(
            context,
            MaterialPageRoute<void>(builder: (_) => const BillForm()),
          );
          ref.invalidate(billsProvider);
        },
        icon: const Icon(Icons.add),
        label: const Text('Add bill'),
      ),
      body: bills.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) =>
            ErrorNotice(e, retry: () => ref.invalidate(billsProvider)),
        data: (items) => ListView(
          padding: const EdgeInsets.fromLTRB(Space.md, Space.sm, Space.md, 96),
          children: [
            Text(
              billDistinction,
              style: Theme.of(context).textTheme.bodyMedium!
                  .copyWith(color: context.colors.onSurfaceVariant),
            ),
            const SizedBox(height: Space.sm),
            if (items.isEmpty)
              const Padding(
                padding: EdgeInsets.symmetric(vertical: Space.md),
                child: Text(
                  'No bills yet. Add your electricity, rent or school fees so they are set aside on the right payday.',
                ),
              ),
            for (final bill in items.cast<Map<String, dynamic>>())
              _BillTile(bill),
          ],
        ),
      ),
    );
  }
}

class _BillTile extends ConsumerWidget {
  const _BillTile(this.bill);
  final Map<String, dynamic> bill;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final active = bill['active'] == true;
    final next = bill['nextDueOn'] as String?;
    final overdue = bill['overdueCount'] as int? ?? 0;
    final lastPaid = bill['lastPaidOn'] as String?;
    final details = [
      '${bill['category']}',
      if (!active && next == null) 'Stopped',
      if (next != null) 'Next due ${formatDay(next)}',
      if (overdue > 0) overdue == 1 ? '1 overdue' : '$overdue overdue',
      if (lastPaid != null) 'Paid ${formatDay(lastPaid)}',
      if (bill['isVariable'] == true) 'Estimate',
    ].join(' · ');
    return Card(
      child: ListTile(
        leading: Icon(billIcon(bill['category'] as String?)),
        title: Text(
          '${bill['name']}',
          maxLines: 1,
          overflow: TextOverflow.ellipsis,
        ),
        subtitle: Text(
          details,
          style: overdue > 0 ? TextStyle(color: context.colors.error) : null,
        ),
        trailing: Text(
          formatMinor(
            (next == null ? bill['amountMinor'] : bill['nextRemainingMinor'])
                as int,
          ),
        ),
        onTap: () => _actions(context, ref),
      ),
    );
  }

  Future<void> _actions(BuildContext context, WidgetRef ref) async {
    final nextId = bill['nextId'] as String?;
    final choice = await showModalBottomSheet<String>(
      context: context,
      builder: (context) => SafeArea(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            if (nextId != null)
              ListTile(
                leading: const Icon(Icons.check_circle_outline),
                title: const Text('Mark paid'),
                subtitle: Text('Due ${formatDay(bill['nextDueOn'])}'),
                onTap: () => Navigator.pop(context, 'pay'),
              ),
            if (bill['active'] == true) ...[
              ListTile(
                leading: const Icon(Icons.edit_outlined),
                title: const Text('Edit future payments'),
                onTap: () => Navigator.pop(context, 'edit'),
              ),
              ListTile(
                leading: const Icon(Icons.event_busy_outlined),
                title: const Text('Stop this bill'),
                subtitle: const Text('Cancels unpaid future payments'),
                onTap: () => Navigator.pop(context, 'cancel'),
              ),
            ],
          ],
        ),
      ),
    );
    if (!context.mounted || choice == null) return;
    if (choice == 'pay') {
      await Navigator.push(
        context,
        MaterialPageRoute<void>(
          builder: (_) => ObligationActions({
            'id': nextId,
            'name': bill['name'],
            'on': bill['nextDueOn'],
            'kind': 'EssentialExpense',
            'debtId': null,
            'amountMinor': -(bill['nextRemainingMinor'] as int),
            'reservedMinor': 0,
          }),
        ),
      );
    } else if (choice == 'edit') {
      await Navigator.push(
        context,
        MaterialPageRoute<void>(builder: (_) => BillForm(existing: bill)),
      );
    } else if (choice == 'cancel') {
      try {
        await ref
            .read(apiProvider)
            .write('/bills/${bill['id']}/cancel-future', {});
      } on ApiFailure catch (e) {
        if (context.mounted) {
          ScaffoldMessenger.of(context)
              .showSnackBar(SnackBar(content: Text(e.message)));
        }
      }
    }
    refreshFinancials(ref);
    ref.invalidate(billsProvider);
  }
}

class BillForm extends ConsumerStatefulWidget {
  const BillForm({super.key, this.existing});
  final Map<String, dynamic>? existing;
  @override
  ConsumerState<BillForm> createState() => _BillFormState();
}

class _BillFormState extends ConsumerState<BillForm> {
  final _form = GlobalKey<FormState>();
  final _name = TextEditingController(), _amount = TextEditingController();
  late final _dateField = TextEditingController(text: _iso(_date));
  String _category = 'Utilities', _frequency = 'Monthly';
  bool _variable = false, _busy = false;
  DateTime _date = DateTime.now().toUtc().add(const Duration(hours: 8));
  String? _error;

  static String _iso(DateTime d) =>
      '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';

  @override
  void initState() {
    super.initState();
    final item = widget.existing;
    if (item != null) {
      _name.text = '${item['name']}';
      _amount.text = ((item['amountMinor'] as int) / 100).toStringAsFixed(2);
      _category = item['category'] as String? ?? _category;
      _variable = item['isVariable'] == true;
    }
  }

  @override
  void dispose() {
    _name.dispose();
    _amount.dispose();
    _dateField.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    if (!_form.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final existing = widget.existing;
      await ref.read(apiProvider).write(
        existing == null ? '/bills' : '/bills/${existing['id']}/future',
        {
          if (existing == null) 'name': _name.text.trim(),
          'category': _category,
          'amountMinor': parseMinor(_amount.text),
          if (existing == null) 'firstOn': _iso(_date),
          if (existing == null) 'frequency': _frequency,
          'isVariable': _variable,
        },
        method: existing == null ? 'POST' : 'PUT',
      );
      if (mounted) {
        refreshFinancials(ref);
        ref.invalidate(billsProvider);
        Navigator.pop(context);
      }
    } on ApiFailure catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final editing = widget.existing != null;
    final today = DateTime.now().toUtc().add(const Duration(hours: 8));
    final first = DateTime(today.year, today.month, today.day);
    return Scaffold(
      appBar: AppBar(
        title: Text(editing ? 'Edit future bill payments' : 'Add bill'),
      ),
      body: SingleChildScrollView(
        padding: const EdgeInsets.all(Space.lg),
        child: Form(
          key: _form,
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            spacing: Space.md,
            children: [
              if (!editing)
                Text(
                  billDistinction,
                  style: Theme.of(context).textTheme.bodyMedium!
                      .copyWith(color: context.colors.onSurfaceVariant),
                ),
              TextFormField(
                controller: _name,
                enabled: !_busy && !editing,
                maxLength: 100,
                decoration: const InputDecoration(
                  labelText: 'Name',
                  hintText: 'For example Meralco or Condo rent',
                ),
                validator: (v) =>
                    (v?.trim().isNotEmpty ?? false) ? null : 'Enter a name.',
              ),
              DropdownButtonFormField<String>(
                isExpanded: true,
                style: Theme.of(context).textTheme.bodyLarge,
                initialValue: _category,
                decoration: const InputDecoration(labelText: 'Category'),
                items: [
                  for (final c in billCategories)
                    DropdownMenuItem(
                      value: c,
                      child: Row(
                        children: [
                          Icon(billIcon(c), size: 18),
                          const SizedBox(width: Space.sm),
                          Text(c),
                        ],
                      ),
                    ),
                ],
                onChanged: _busy ? null : (v) => setState(() => _category = v!),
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
              SwitchListTile(
                contentPadding: EdgeInsets.zero,
                title: const Text('Amount varies'),
                subtitle: const Text(
                  'Use your best estimate. You can record the actual amount when you pay.',
                ),
                value: _variable,
                onChanged: _busy ? null : (v) => setState(() => _variable = v),
              ),
              if (!editing) ...[
                DateField(
                  controller: _dateField,
                  label: 'Next due date',
                  pickerOnly: true,
                  enabled: !_busy,
                  firstDate: first,
                  lastDate: first.add(const Duration(days: 366)),
                  onPicked: (selected) {
                    if (mounted) setState(() => _date = selected);
                  },
                ),
                DropdownButtonFormField<String>(
                  isExpanded: true,
                  style: Theme.of(context).textTheme.bodyLarge,
                  initialValue: _frequency,
                  decoration: const InputDecoration(labelText: 'Repeat'),
                  items: const [
                    DropdownMenuItem(
                      value: 'Monthly',
                      child: Text(
                        'Monthly',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                      ),
                    ),
                    DropdownMenuItem(
                      value: 'Semimonthly',
                      child: Text(
                        'Twice a month (15th and month end)',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                      ),
                    ),
                    DropdownMenuItem(
                      value: 'Once',
                      child: Text(
                        'One-off',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                      ),
                    ),
                  ],
                  onChanged: _busy
                      ? null
                      : (v) => setState(() => _frequency = v!),
                ),
              ],
              if (_error != null)
                Text(
                  _error!,
                  style: TextStyle(color: Theme.of(context).colorScheme.error),
                ),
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
}
