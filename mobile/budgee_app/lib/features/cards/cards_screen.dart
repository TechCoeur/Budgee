import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';
import 'approval_slip_picker.dart';

final cardSummariesProvider = FutureProvider.autoDispose<List<dynamic>>(
  (ref) async => await ref.watch(apiProvider).get('/cards') as List<dynamic>,
);

class CardsScreen extends ConsumerWidget {
  const CardsScreen({super.key});

  Future<void> _addCard(BuildContext context, WidgetRef ref) async {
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
        builder: (_) => _AddCardDialog(creditDebts: creditDebts),
      );
      if (saved == true) {
        ref.invalidate(cardSummariesProvider);
        refreshFinancials(ref);
      }
    } on ApiFailure catch (e) {
      if (context.mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.message)));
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
            // Bottom space keeps the floating "Add card" button off the last card.
            padding: const EdgeInsets.fromLTRB(
              Space.md,
              Space.sm,
              Space.md,
              96,
            ),
            children: [
              Text(
                'Budgee totals reflect your entries, which may differ from your bank. A personal cap does not block a payment.',
                style: Theme.of(context).textTheme.bodyMedium!
                    .copyWith(color: context.colors.onSurfaceVariant),
              ),
              const SizedBox(height: Space.sm),
              if (cards.isEmpty)
                EmptyState(
                  title: 'No cards yet',
                  message: 'Add a card to set a personal spending cap.',
                  actionLabel: 'Add your first card',
                  onAction: () => _addCard(context, ref),
                ),
              for (final item in cards.cast<Map<String, dynamic>>())
                _CardTile(item),
            ],
          ),
        ),
  );
}

class _AddCardDialog extends ConsumerStatefulWidget {
  const _AddCardDialog({required this.creditDebts});
  final List<Map<String, dynamic>> creditDebts;

  @override
  ConsumerState<_AddCardDialog> createState() => _AddCardDialogState();
}

class _AddCardDialogState extends ConsumerState<_AddCardDialog> {
  final _form = GlobalKey<FormState>();
  final _name = TextEditingController();
  final _institution = TextEditingController();
  final _lastFour = TextEditingController();
  final _cap = TextEditingController();
  final _creditLimit = TextEditingController();
  final _cutoff = TextEditingController(text: '15');
  final _due = TextEditingController(text: '5');
  final _warning = TextEditingController(text: '80');
  int _kind = 0;
  int _period = 0;
  String? _debtId;
  String? _error;
  bool _saving = false;

  @override
  void dispose() {
    for (final c in [
      _name,
      _institution,
      _lastFour,
      _cap,
      _creditLimit,
      _cutoff,
      _due,
      _warning,
    ]) {
      c.dispose();
    }
    super.dispose();
  }

  String? _required(String? value) =>
      value == null || value.trim().isEmpty ? 'This field is required.' : null;

  String? _amount(String? value, {bool optional = false}) {
    if (optional && (value == null || value.trim().isEmpty)) return null;
    try {
      if (parseMinor(value ?? '') > 0) return null;
    } on FormatException {
      // Show the same guidance for invalid and zero amounts.
    }
    return 'Enter an amount greater than zero (up to 2 decimals).';
  }

  String? _day(String? value) {
    final day = int.tryParse(value?.trim() ?? '');
    return day != null && day >= 1 && day <= 31
        ? null
        : 'Enter a day from 1 to 31.';
  }

  String? _warningPercent(String? value) {
    final percent = int.tryParse(value?.trim() ?? '');
    return percent != null && percent >= 1 && percent <= 99
        ? null
        : 'Enter a percentage from 1 to 99.';
  }

  Future<void> _save() async {
    setState(() => _error = null);
    if (!_form.currentState!.validate()) return;
    setState(() => _saving = true);
    try {
      await ref.read(apiProvider).write('/cards', {
        'name': _name.text.trim(),
        'institution': _institution.text.trim(),
        'lastFour': _lastFour.text.trim().isEmpty
            ? null
            : _lastFour.text.trim(),
        'kind': _kind == 0 ? 'Credit' : 'Debit',
        'debtId': _kind == 0 ? _debtId : null,
        'period': ['StatementCycle', 'Weekly', 'Monthly'][_period],
        'cutoffDay': _kind == 0 ? int.parse(_cutoff.text.trim()) : null,
        'dueDay': _kind == 0 ? int.parse(_due.text.trim()) : null,
        'capMinor': parseMinor(_cap.text),
        'creditLimitMinor': _kind == 0 && _creditLimit.text.trim().isNotEmpty
            ? parseMinor(_creditLimit.text)
            : null,
        'warningPercent': int.parse(_warning.text.trim()),
        'alertsEnabled': true,
      });
      if (mounted) Navigator.pop(context, true);
    } on ApiFailure catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Dialog(
      insetPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 24),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 520, maxHeight: 760),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(24, 24, 24, 12),
              child: Align(
                alignment: Alignment.centerLeft,
                child: Text(
                  'Add a card',
                  style: Theme.of(context).textTheme.headlineSmall,
                ),
              ),
            ),
            Flexible(
              child: SingleChildScrollView(
                padding: const EdgeInsets.fromLTRB(24, 4, 24, 12),
                child: Form(
                  key: _form,
                  autovalidateMode: AutovalidateMode.onUserInteraction,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        'Track the activity you enter yourself. Budgee does not connect to your bank.',
                      ),
                      const SizedBox(height: 20),
                      DropdownButtonFormField<int>(
                        isExpanded: true,
                        style: Theme.of(context).textTheme.bodyLarge,
                        initialValue: _kind,
                        decoration: const InputDecoration(
                          labelText: 'Card type',
                          border: OutlineInputBorder(),
                        ),
                        items: const [
                          DropdownMenuItem(
                            value: 0,
                            child: Text(
                              'Credit card',
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                            ),
                          ),
                          DropdownMenuItem(
                            value: 1,
                            child: Text(
                              'Debit card',
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                            ),
                          ),
                        ],
                        onChanged: _saving
                            ? null
                            : (value) => setState(() {
                                _kind = value!;
                                _period = _kind == 0 ? 0 : 2;
                                _error = null;
                              }),
                      ),
                      const SizedBox(height: 16),
                      TextFormField(
                        controller: _name,
                        textCapitalization: TextCapitalization.words,
                        decoration: const InputDecoration(
                          labelText: 'Card nickname',
                          hintText: 'e.g. Everyday card',
                          border: OutlineInputBorder(),
                        ),
                        validator: _required,
                      ),
                      const SizedBox(height: 16),
                      TextFormField(
                        controller: _institution,
                        textCapitalization: TextCapitalization.words,
                        decoration: const InputDecoration(
                          labelText: 'Bank or institution',
                          border: OutlineInputBorder(),
                        ),
                        validator: _required,
                      ),
                      const SizedBox(height: 16),
                      TextFormField(
                        controller: _lastFour,
                        maxLength: 4,
                        keyboardType: TextInputType.number,
                        decoration: const InputDecoration(
                          labelText: 'Last 4 digits (optional)',
                          border: OutlineInputBorder(),
                        ),
                        validator: (value) =>
                            value == null ||
                                value.isEmpty ||
                                RegExp(r'^\d{4}$').hasMatch(value)
                            ? null
                            : 'Enter exactly 4 digits.',
                      ),
                      const SizedBox(height: 8),
                      if (_kind == 0) ...[
                        Text(
                          'Saving this card also creates its Credit Card debt with a starting balance of ₱0.00. Purchases you record will increase that balance. Set a payment schedule in Finance when you need one.',
                        ),
                        if (widget.creditDebts.isNotEmpty) ...[
                          const SizedBox(height: 16),
                          DropdownButtonFormField<String>(
                            style: Theme.of(context).textTheme.bodyLarge,
                            initialValue: _debtId,
                            isExpanded: true,
                            decoration: const InputDecoration(
                              labelText: 'Link an existing debt (optional)',
                              border: OutlineInputBorder(),
                              helperText: 'Choose one only if this card is already in Finance.',
                            ),
                            items: [
                              const DropdownMenuItem<String>(
                                value: null,
                                child: Text(
                                  'Create a new debt',
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                ),
                              ),
                              ...widget.creditDebts.map(
                                (d) => DropdownMenuItem(
                                  value: d['id'] as String,
                                  child: Text(
                                    d['name'] as String,
                                    overflow: TextOverflow.ellipsis,
                                  ),
                                ),
                              ),
                            ],
                            onChanged: _saving
                                ? null
                                : (value) => setState(() => _debtId = value),
                          ),
                        ],
                        const SizedBox(height: 16),
                        TextFormField(
                          controller: _cutoff,
                          keyboardType: TextInputType.number,
                          decoration: const InputDecoration(
                            labelText: 'Statement cutoff day',
                            helperText: 'Day of the month, 1–31',
                            border: OutlineInputBorder(),
                          ),
                          validator: _day,
                        ),
                        const SizedBox(height: 16),
                        TextFormField(
                          controller: _due,
                          keyboardType: TextInputType.number,
                          decoration: const InputDecoration(
                            labelText: 'Payment due day',
                            helperText: 'Day of the month, 1–31',
                            border: OutlineInputBorder(),
                          ),
                          validator: _day,
                        ),
                        const SizedBox(height: 16),
                        TextFormField(
                          controller: _creditLimit,
                          keyboardType: const TextInputType.numberWithOptions(
                            decimal: true,
                          ),
                          decoration: const InputDecoration(
                            labelText: 'Bank credit limit (optional)',
                            prefixText: '₱ ',
                            border: OutlineInputBorder(),
                          ),
                          validator: (v) => _amount(v, optional: true),
                        ),
                      ] else
                        DropdownButtonFormField<int>(
                          isExpanded: true,
                          style: Theme.of(context).textTheme.bodyLarge,
                          initialValue: _period,
                          decoration: const InputDecoration(
                            labelText: 'Spending period',
                            border: OutlineInputBorder(),
                          ),
                          items: const [
                            DropdownMenuItem(
                              value: 1,
                              child: Text(
                                'Weekly',
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                              ),
                            ),
                            DropdownMenuItem(
                              value: 2,
                              child: Text(
                                'Monthly',
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                              ),
                            ),
                          ],
                          onChanged: _saving
                              ? null
                              : (value) => setState(() => _period = value!),
                        ),
                      const SizedBox(height: 16),
                      TextFormField(
                        controller: _cap,
                        keyboardType: const TextInputType.numberWithOptions(
                          decimal: true,
                        ),
                        decoration: const InputDecoration(
                          labelText: 'Personal spending cap',
                          prefixText: '₱ ',
                          border: OutlineInputBorder(),
                        ),
                        validator: _amount,
                      ),
                      const SizedBox(height: 16),
                      TextFormField(
                        controller: _warning,
                        keyboardType: TextInputType.number,
                        decoration: const InputDecoration(
                          labelText: 'Early warning',
                          suffixText: '%',
                          helperText:
                              'Notify when you reach this share of your cap',
                          border: OutlineInputBorder(),
                        ),
                        validator: _warningPercent,
                      ),
                      if (_error != null) ...[
                        const SizedBox(height: 16),
                        Semantics(
                          liveRegion: true,
                          child: Text(
                            _error!,
                            style: TextStyle(color: scheme.error),
                          ),
                        ),
                      ],
                    ],
                  ),
                ),
              ),
            ),
            Padding(
              padding: const EdgeInsets.fromLTRB(16, 8, 16, 16),
              child: Row(
                mainAxisAlignment: MainAxisAlignment.end,
                children: [
                  TextButton(
                    onPressed: _saving
                        ? null
                        : () => Navigator.pop(context, false),
                    child: const Text('Cancel'),
                  ),
                  const SizedBox(width: 8),
                  FilledButton(
                    onPressed: _saving ? null : _save,
                    child: Text(_saving ? 'Saving…' : 'Save card'),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _CardTile extends ConsumerWidget {
  const _CardTile(this.summary);
  final Map<String, dynamic> summary;
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final card = summary['card'] as Map<String, dynamic>;
    final credit = card['kind'] == 'Credit';
    final warning = summary['warning'] as String;
    final text = Theme.of(context).textTheme;
    final cap = card['capMinor'] as int;
    final spent = summary['spentMinor'] as int;
    final ratio = cap <= 0 ? 0.0 : (spent / cap).clamp(0.0, 1.0);
    final barColor = switch (warning) {
      'limit' => context.colors.error,
      'near' => context.warningText,
      _ => context.colors.primary,
    };
    Widget detail(String label, String value) => Padding(
      padding: const EdgeInsets.only(top: Space.xs),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Expanded(
            child: Text(
              label,
              style: text.bodyMedium!.copyWith(
                color: context.colors.onSurfaceVariant,
              ),
            ),
          ),
          const SizedBox(width: Space.sm),
          Expanded(
            child: Text(
              value,
              textAlign: TextAlign.end,
              style: text.bodyMedium!.merge(weight(FontWeight.w600)),
            ),
          ),
        ],
      ),
    );
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(Space.md),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                ExcludeSemantics(
                  child: CircleAvatar(
                    radius: 20,
                    backgroundColor: context.colors.primaryContainer,
                    child: Icon(
                      credit
                          ? Icons.credit_card
                          : Icons.account_balance_wallet_outlined,
                      color: context.colors.primary,
                      size: 20,
                    ),
                  ),
                ),
                const SizedBox(width: Space.sm + 4),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(card['name'] as String, style: text.titleMedium),
                      Text(
                        '${card['institution']} · ${credit ? 'Credit' : 'Debit'}${card['lastFour'] == null ? '' : ' · ••••${card['lastFour']}'}',
                        style: text.bodyMedium!.copyWith(
                          color: context.colors.onSurfaceVariant,
                        ),
                      ),
                    ],
                  ),
                ),
              ],
            ),
            const SizedBox(height: Space.md),
            Text(
              '${formatMinor(spent)} spent of ${formatMinor(cap)} · ${formatMinor(summary['remainingMinor'] as int)} left',
              style: text.bodyLarge!.merge(weight(FontWeight.w700)),
            ),
            const SizedBox(height: Space.sm),
            Semantics(
              label: 'Personal cap used',
              value: '${(ratio * 100).round()} percent',
              child: ClipRRect(
                borderRadius: BorderRadius.circular(4),
                child: LinearProgressIndicator(
                  value: ratio,
                  minHeight: 8,
                  color: barColor,
                ),
              ),
            ),
            const SizedBox(height: Space.sm),
            Text(
              '${formatDay(summary['periodStart'])} to ${formatDay(summary['periodEnd'])} · Last updated ${formatMoment(card['updatedAt'])}',
              style: text.bodySmall,
            ),
            if (warning == 'near' || warning == 'limit')
              Padding(
                padding: const EdgeInsets.only(top: Space.sm),
                child: Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: Space.sm + 4,
                    vertical: 6,
                  ),
                  decoration: BoxDecoration(
                    color: warning == 'limit'
                        ? context.colors.errorContainer
                        : context.warningSurface,
                    borderRadius: BorderRadius.circular(20),
                  ),
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Icon(
                        warning == 'limit'
                            ? Icons.error_outline
                            : Icons.warning_amber_rounded,
                        size: 18,
                        color: warning == 'limit'
                            ? context.colors.onErrorContainer
                            : context.warningText,
                      ),
                      const SizedBox(width: 6),
                      Flexible(
                        child: Text(
                          warning == 'limit'
                              ? 'Personal spending cap reached'
                              : 'Approaching your personal spending cap',
                          style: text.labelLarge!.copyWith(
                            color: warning == 'limit'
                                ? context.colors.onErrorContainer
                                : context.warningText,
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            const SizedBox(height: Space.sm),
            const Divider(),
            if (credit) ...[
              detail(
                'Outstanding',
                formatMinor(summary['outstandingMinor'] as int),
              ),
              if (summary['availableCreditMinor'] != null)
                detail(
                  'Estimated available credit',
                  formatMinor(summary['availableCreditMinor'] as int),
                ),
              detail('Next cutoff', formatDay(summary['periodEnd'])),
              detail(
                'Next recorded payment',
                summary['nextPaymentDueOn'] == null
                    ? 'No upcoming payment recorded'
                    : formatDay(summary['nextPaymentDueOn']),
              ),
            ] else ...[
              detail(
                'Recorded wallet',
                formatMinor(summary['recordedCashMinor'] as int),
              ),
              detail(
                'Safe to spend',
                formatMinor(summary['safeToSpendMinor'] as int),
              ),
            ],
            const SizedBox(height: Space.md),
            SizedBox(
              width: double.infinity,
              child: FilledButton.icon(
                onPressed: () => _addEntry(context, ref, card),
                icon: const Icon(Icons.add),
                label: const Text('Record activity'),
              ),
            ),
            const SizedBox(height: Space.xs),
            Row(
              children: [
                Expanded(
                  child: TextButton.icon(
                    onPressed: () => _settings(context, ref, card),
                    icon: const Icon(Icons.tune, size: 18),
                    label: const Text('Edit cap'),
                  ),
                ),
                Expanded(
                  child: TextButton.icon(
                    onPressed: () => Navigator.push(
                      context,
                      MaterialPageRoute<void>(
                        builder: (_) => _CardHistory(card),
                      ),
                    ),
                    icon: const Icon(Icons.history, size: 18),
                    label: const Text('Activity'),
                  ),
                ),
              ],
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
    final saved = await showDialog<bool>(
      context: context,
      builder: (_) => _RecordCardActivityDialog(card: card),
    );
    if (saved == true) {
      ref.invalidate(cardSummariesProvider);
      refreshFinancials(ref);
    }
  }
}

class _RecordCardActivityDialog extends ConsumerStatefulWidget {
  const _RecordCardActivityDialog({required this.card});
  final Map<String, dynamic> card;

  @override
  ConsumerState<_RecordCardActivityDialog> createState() =>
      _RecordCardActivityDialogState();
}

class _RecordCardActivityDialogState
    extends ConsumerState<_RecordCardActivityDialog> {
  final _form = GlobalKey<FormState>();
  final _amount = TextEditingController();
  final _merchant = TextEditingController();
  final _reference = TextEditingController();
  final _months = TextEditingController();
  final _interest = TextEditingController();
  final _note = TextEditingController();
  late final _date = TextEditingController(text: _today());
  int _kind = 0;
  bool _installments = false;
  int _interestMode = 0;
  bool _saving = false;
  String? _error;
  Map<String, dynamic>? _slip;
  bool get _credit => widget.card['kind'] == 'Credit';
  bool get _existing => _kind == 6;
  bool get _hasTerms => _credit && (_kind == 0 || _existing);

  static String _today() {
    final now = DateTime.now().toUtc().add(const Duration(hours: 8));
    return '${now.year.toString().padLeft(4, '0')}-${now.month.toString().padLeft(2, '0')}-${now.day.toString().padLeft(2, '0')}';
  }

  @override
  void dispose() {
    for (final c in [
      _amount,
      _merchant,
      _reference,
      _months,
      _interest,
      _note,
      _date,
    ]) {
      c.dispose();
    }
    super.dispose();
  }

  String? _validAmount(String? text, {bool allowZero = false}) {
    try {
      final minor = parseMinor(text ?? '');
      if (minor > 0 || allowZero) return null;
    } on FormatException {
      // Show one consistent validation message.
    }
    return allowZero
        ? 'Enter pesos with up to 2 decimals.'
        : 'Enter an amount greater than zero.';
  }

  String? _validDate(String? value) {
    final date = DateTime.tryParse(value ?? '');
    if (date == null ||
        value?.length != 10 ||
        '${date.year.toString().padLeft(4, '0')}-${date.month.toString().padLeft(2, '0')}-${date.day.toString().padLeft(2, '0')}' !=
            value) {
      return 'Enter a valid date as YYYY-MM-DD.';
    }
    final today = DateTime.parse(_today());
    if (date.isAfter(today) ||
        date.isBefore(today.subtract(const Duration(days: 731)))) {
      return 'Choose a date within the past two years.';
    }
    return null;
  }

  Future<void> _pickSlip() async {
    try {
      final slip = await pickApprovalSlip();
      if (slip != null && mounted) {
        setState(() {
          _slip = slip;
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
    setState(() => _saving = true);
    try {
      await ref.read(apiProvider).write('/cards/${widget.card['id']}/entries', {
        'kind': {
          0: 'Purchase',
          4: 'DebitDeposit',
          5: 'DebitWithdrawal',
          6: 'ExistingBalance',
        }[_kind],
        'amountMinor': parseMinor(_amount.text),
        'actualOn': _date.text,
        'merchant': _kind == 0 && _merchant.text.trim().isNotEmpty
            ? _merchant.text.trim()
            : null,
        'itemReference': _kind == 0 && _reference.text.trim().isNotEmpty
            ? _reference.text.trim()
            : null,
        'paymentPlan': _hasTerms && _installments ? 'Installments' : 'OneTime',
        'installmentMonths': _hasTerms && _installments
            ? int.parse(_months.text)
            : null,
        'expectedInterestMinor':
            _hasTerms && _installments && _interestMode == 1
            ? parseMinor(_interest.text)
            : null,
        'expectedInterestRateBps':
            _hasTerms && _installments && _interestMode == 2
            ? parseMinor(_interest.text)
            : null,
        'approvalSlip': _credit && _kind == 0 ? _slip : null,
        'note': _note.text.trim(),
      });
      if (mounted) Navigator.pop(context, true);
    } on ApiFailure catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) => Dialog(
    insetPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 24),
    child: ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 520, maxHeight: 760),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(24, 24, 24, 12),
            child: Align(
              alignment: Alignment.centerLeft,
              child: Text(
                'Record card activity',
                style: Theme.of(context).textTheme.headlineSmall,
              ),
            ),
          ),
          Flexible(
            child: SingleChildScrollView(
              padding: const EdgeInsets.fromLTRB(24, 4, 24, 12),
              child: Form(
                key: _form,
                autovalidateMode: AutovalidateMode.onUserInteraction,
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'For ${widget.card['name']}. Enter activity manually; Budgee cannot see bank transactions.',
                    ),
                    const SizedBox(height: 16),
                    DropdownButtonFormField<int>(
                      isExpanded: true,
                      style: Theme.of(context).textTheme.bodyLarge,
                      initialValue: _kind,
                      decoration: const InputDecoration(
                        labelText: 'Activity type',
                        border: OutlineInputBorder(),
                      ),
                      items: [
                        const DropdownMenuItem(
                          value: 0,
                          child: Text(
                            'Purchase',
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                          ),
                        ),
                        if (_credit)
                          const DropdownMenuItem(
                            value: 6,
                            child: Text(
                              'Existing balance',
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                            ),
                          ),
                        if (!_credit)
                          const DropdownMenuItem(
                            value: 4,
                            child: Text(
                              'Debit deposit',
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                            ),
                          ),
                        if (!_credit)
                          const DropdownMenuItem(
                            value: 5,
                            child: Text(
                              'Debit withdrawal',
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                            ),
                          ),
                      ],
                      onChanged: _saving
                          ? null
                          : (value) => setState(() => _kind = value!),
                    ),
                    const SizedBox(height: 16),
                    TextFormField(
                      controller: _amount,
                      keyboardType: const TextInputType.numberWithOptions(
                        decimal: true,
                      ),
                      decoration: const InputDecoration(
                        labelText: 'Amount',
                        prefixText: '₱ ',
                        border: OutlineInputBorder(),
                      ),
                      validator: _validAmount,
                    ),
                    const SizedBox(height: 16),
                    DateField(
                      controller: _date,
                      label: _existing ? 'Balance as of' : 'Transaction date',
                      validator: _validDate,
                    ),
                    if (_existing) ...[
                      const SizedBox(height: 8),
                      const Text(
                        'Use this for a balance the card already had before you added it to Budgee. It adds to what you owe on this card and schedules its payoff, but does not count as new spending.',
                      ),
                    ],
                    if (_kind == 0) ...[
                      const SizedBox(height: 16),
                      TextFormField(
                        controller: _merchant,
                        maxLength: 100,
                        decoration: const InputDecoration(
                          labelText: 'Merchant (optional)',
                          border: OutlineInputBorder(),
                        ),
                      ),
                      const SizedBox(height: 8),
                      TextFormField(
                        controller: _reference,
                        maxLength: 100,
                        decoration: const InputDecoration(
                          labelText: 'Item or receipt number (optional)',
                          border: OutlineInputBorder(),
                        ),
                      ),
                    ],
                    if (_hasTerms) ...[
                      const SizedBox(height: 8),
                      DropdownButtonFormField<bool>(
                        isExpanded: true,
                        style: Theme.of(context).textTheme.bodyLarge,
                        initialValue: _installments,
                        decoration: const InputDecoration(
                          labelText: 'Payment terms',
                          border: OutlineInputBorder(),
                        ),
                        items: [
                          DropdownMenuItem(
                            value: false,
                            child: Text(
                              _existing
                                  ? 'Pay in full on next due date'
                                  : 'One-time payment',
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                            ),
                          ),
                          DropdownMenuItem(
                            value: true,
                            child: Text(
                              _existing
                                  ? 'Pay off over several months'
                                  : 'Installments',
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                            ),
                          ),
                        ],
                        onChanged: _saving
                            ? null
                            : (v) => setState(() => _installments = v!),
                      ),
                      if (_installments) ...[
                        const SizedBox(height: 16),
                        TextFormField(
                          controller: _months,
                          keyboardType: TextInputType.number,
                          decoration: const InputDecoration(
                            labelText: 'Number of months',
                            helperText: '2–60 months',
                            border: OutlineInputBorder(),
                          ),
                          validator: (value) {
                            final months = int.tryParse(value ?? '');
                            return months != null && months >= 2 && months <= 60
                                ? null
                                : 'Enter 2 to 60 months.';
                          },
                        ),
                        const SizedBox(height: 16),
                        DropdownButtonFormField<int>(
                          isExpanded: true,
                          style: Theme.of(context).textTheme.bodyLarge,
                          initialValue: _interestMode,
                          decoration: const InputDecoration(
                            labelText: 'Expected interest (optional)',
                            border: OutlineInputBorder(),
                          ),
                          items: const [
                            DropdownMenuItem(
                              value: 0,
                              child: Text(
                                'Not entered',
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                              ),
                            ),
                            DropdownMenuItem(
                              value: 1,
                              child: Text(
                                'Total amount in pesos',
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                              ),
                            ),
                            DropdownMenuItem(
                              value: 2,
                              child: Text(
                                'Rate per month (%)',
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                              ),
                            ),
                          ],
                          onChanged: _saving
                              ? null
                              : (v) => setState(() => _interestMode = v!),
                        ),
                        if (_interestMode != 0) ...[
                          const SizedBox(height: 16),
                          TextFormField(
                            controller: _interest,
                            keyboardType: const TextInputType.numberWithOptions(
                              decimal: true,
                            ),
                            decoration: InputDecoration(
                              labelText: _interestMode == 1
                                  ? 'Total expected interest'
                                  : 'Interest rate per month',
                              prefixText: _interestMode == 1 ? '₱ ' : null,
                              suffixText: _interestMode == 2
                                  ? '% a month'
                                  : null,
                              helperText: _interestMode == 2
                                  ? (_existing
                                        ? 'Charged on the starting balance each month'
                                        : 'Charged on the original purchase each month')
                                  : null,
                              border: const OutlineInputBorder(),
                            ),
                            validator: (v) {
                              final error = _validAmount(v, allowZero: true);
                              if (error != null) return error;
                              return _interestMode == 2 &&
                                      parseMinor(v!) > 10000
                                  ? 'Enter a rate from 0 to 100%.'
                                  : null;
                            },
                          ),
                        ],
                      ],
                    ],
                    if (_credit && _kind == 0) ...[
                      const SizedBox(height: 16),
                      if (kIsWeb)
                        OutlinedButton.icon(
                          onPressed: _saving ? null : _pickSlip,
                          icon: const Icon(Icons.image_outlined),
                          label: Text(
                            _slip == null
                                ? 'Add approval slip (optional)'
                                : 'Slip: ${_slip!['fileName']}',
                          ),
                        )
                      else
                        const Text(
                          'Approval slip upload is available on the web and PWA.',
                        ),
                      if (_slip != null)
                        TextButton(
                          onPressed: _saving
                              ? null
                              : () => setState(() => _slip = null),
                          child: const Text('Remove slip'),
                        ),
                      const Text(
                        'JPEG or PNG, up to 2 MB. Avoid including your full card number or security code.',
                      ),
                    ],
                    const SizedBox(height: 16),
                    TextFormField(
                      controller: _note,
                      maxLength: 300,
                      maxLines: 2,
                      decoration: const InputDecoration(
                        labelText: 'Other details (optional)',
                        border: OutlineInputBorder(),
                      ),
                    ),
                    if (_error != null) ...[
                      const SizedBox(height: 12),
                      Semantics(
                        liveRegion: true,
                        child: Text(
                          _error!,
                          style: TextStyle(
                            color: Theme.of(context).colorScheme.error,
                          ),
                        ),
                      ),
                    ],
                  ],
                ),
              ),
            ),
          ),
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 8, 16, 16),
            child: Row(
              mainAxisAlignment: MainAxisAlignment.end,
              children: [
                TextButton(
                  onPressed: _saving
                      ? null
                      : () => Navigator.pop(context, false),
                  child: const Text('Cancel'),
                ),
                const SizedBox(width: 8),
                FilledButton(
                  onPressed: _saving ? null : _save,
                  child: Text(_saving ? 'Recording…' : 'Record activity'),
                ),
              ],
            ),
          ),
        ],
      ),
    ),
  );
}

class _CardHistory extends ConsumerStatefulWidget {
  const _CardHistory(this.card);
  final Map<String, dynamic> card;
  @override
  ConsumerState<_CardHistory> createState() => _CardHistoryState();
}

class _CardHistoryState extends ConsumerState<_CardHistory> {
  late Future<List<dynamic>> entries = _load();
  String _interestDescription(Map<String, dynamic> entry) {
    if (entry['expectedInterestMinor'] != null) {
      return formatMinor(entry['expectedInterestMinor'] as int);
    }
    if (entry['expectedInterestRateBps'] != null) {
      return '${((entry['expectedInterestRateBps'] as int) / 100).toStringAsFixed(2)}%';
    }
    return 'not entered';
  }

  Future<List<dynamic>> _load() async =>
      await ref.read(apiProvider).get('/cards/${widget.card['id']}/entries')
          as List<dynamic>;

  Future<void> _viewSlip(Map<String, dynamic> entry) async {
    try {
      final result =
          await ref
                  .read(apiProvider)
                  .get('/card-entries/${entry['id']}/approval-slip')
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
      if (mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.message)));
      }
    }
  }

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
                style: Theme.of(context).textTheme.bodyLarge,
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
            ListTile(
              leading: const Icon(Icons.add_circle_outline),
              title: const Text('Record activity'),
              subtitle: const Text('Enter a purchase or card movement'),
              onTap: () async {
                final saved = await showDialog<bool>(
                  context: context,
                  builder: (_) => _RecordCardActivityDialog(card: widget.card),
                );
                if (saved == true && mounted) {
                  ref.invalidate(cardSummariesProvider);
                  refreshFinancials(ref);
                  setState(() => entries = _load());
                }
              },
            ),
            ListTile(
              leading: const Icon(Icons.link),
              title: const Text('Link a confirmed payment'),
              subtitle: const Text(
                'Link an existing payment to avoid deducting cash twice.',
              ),
              onTap: _linkPayment,
            ),
            const Padding(
              padding: EdgeInsets.fromLTRB(16, 8, 16, 0),
              child: SectionHeading('Entries'),
            ),
            for (final entry in items)
              Card(
                margin: const EdgeInsets.fromLTRB(16, 0, 16, 8),
                child: Padding(
                  padding: const EdgeInsets.fromLTRB(16, 12, 8, 4),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Padding(
                        padding: const EdgeInsets.only(right: 8),
                        child: Row(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Expanded(
                              child: Text(
                                (entry['kind'] as String).replaceAllMapped(
                                  RegExp(r'([a-z])([A-Z])'),
                                  (m) => '${m[1]} ${m[2]}',
                                ),
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                            ),
                            const SizedBox(width: 8),
                            Text(
                              formatMinor(entry['amountMinor'] as int),
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                          ],
                        ),
                      ),
                      const SizedBox(height: 2),
                      DefaultTextStyle.merge(
                        style: Theme.of(context).textTheme.bodySmall!
                            .copyWith(fontSize: 13, height: 1.45),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              [
                                formatDay(entry['actualOn']),
                                if (entry['paymentId'] != null)
                                  'Linked payment; correct in Debts or Expenses'
                                else if (entry['note'] case final String note
                                    when note.isNotEmpty)
                                  note,
                              ].join(' · '),
                            ),
                            if (entry['merchant'] != null)
                              Text('Merchant: ${entry['merchant']}'),
                            if (entry['itemReference'] != null)
                              Text('Item / receipt: ${entry['itemReference']}'),
                            if (entry['paymentPlan'] == 'Installments')
                              Text(
                                '${entry['installmentMonths']} months · Expected interest: ${_interestDescription(entry)}',
                              ),
                          ],
                        ),
                      ),
                      Row(
                        children: [
                          if (entry['hasApprovalSlip'] == true)
                            TextButton.icon(
                              style: TextButton.styleFrom(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 4,
                                ),
                              ),
                              onPressed: () => _viewSlip(entry),
                              icon: const Icon(Icons.image_outlined, size: 18),
                              label: const Text('View approval slip'),
                            ),
                          const Spacer(),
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
                    ],
                  ),
                ),
              ),
            const SizedBox(height: 24),
          ],
        );
      },
    ),
  );
}
