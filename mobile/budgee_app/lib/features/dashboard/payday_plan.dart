import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';

/// BG-55: obligations grouped into the payday period that should cover them.
/// Read-only. Nothing here confirms income or marks a payment paid.
class PaydayPlanPanel extends ConsumerWidget {
  const PaydayPlanPanel({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) => ref
      .watch(paydayPlanProvider)
      .when(
        loading: () => const Padding(
          padding: EdgeInsets.all(Space.md),
          child: Center(child: CircularProgressIndicator()),
        ),
        error: (error, _) =>
            ErrorNotice(error, retry: () => ref.invalidate(paydayPlanProvider)),
        data: (plan) => _PaydayPlanView(plan),
      );
}

/// BG-64 payable types, in the order the API returns them.
String payableTypeLabel(String type) => switch (type) {
  'bills' => 'Bills',
  'cards' => 'Card dues',
  'debts' => 'Debt payments',
  'loans' => 'Loan payments',
  _ => 'Expenses',
};

String paydayPeriodLabel(Map<String, dynamic> interval) {
  final start = interval['startsOn'] as String?;
  final end = formatDay(interval['endsOn']);
  return start == null
      ? 'Before your next payday · through $end'
      : 'Payday ${formatDay(start)} · through $end';
}

class _PaydayPlanView extends StatelessWidget {
  const _PaydayPlanView(this.plan);
  final Map<String, dynamic> plan;

  @override
  Widget build(BuildContext context) {
    final intervals = plan['intervals'] as List<dynamic>;
    final paydays = plan['paydays'] as List<dynamic>;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        const SectionHeading('By payday'),
        MoneyCard(
          'Actual available money',
          formatMinor(plan['confirmedAvailableMinor'] as int),
          'Confirmed cash today. Expected paydays below are not spendable until received.',
        ),
        if (paydays.isEmpty)
          const Padding(
            padding: EdgeInsets.symmetric(vertical: Space.sm),
            child: Text(
              'Add an income source marked as a payday to group your bills by payday.',
            ),
          ),
        for (final interval in intervals)
          _IntervalCard(interval as Map<String, dynamic>),
      ],
    );
  }
}

class _IntervalCard extends StatelessWidget {
  const _IntervalCard(this.interval);
  final Map<String, dynamic> interval;

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    final income = interval['income'] as List<dynamic>;
    final obligations = interval['obligations'] as List<dynamic>;
    final shortages = interval['shortages'] as List<dynamic>;
    final remainder = interval['projectedRemainderMinor'] as int;
    final current = interval['isCurrent'] as bool;
    // BG-64: the backend total, so this always matches what the plan protects.
    final setAside =
        (interval['toSetAsideMinor'] ?? interval['remainingDueMinor']) as int;
    final payables = (interval['payables'] as List<dynamic>? ?? const [])
        .cast<Map<String, dynamic>>();
    final carriedOver = interval['carriedOverMinor'] as int? ?? 0;
    final setAsides = (interval['setAsides'] as List<dynamic>? ?? const [])
        .cast<Map<String, dynamic>>();
    final planned = interval['setAsideMinor'] as int? ?? 0;
    return Card(
      child: ExpansionTile(
        initiallyExpanded: current,
        shape: const Border(),
        collapsedShape: const Border(),
        title: Text(paydayPeriodLabel(interval)),
        subtitle: Text(
          '${current ? 'Current period · ' : ''}'
          'Set aside ${formatMinor(setAside)} · '
          '${remainder < 0 ? 'Short ${formatMinor(-remainder)}' : 'Left ${formatMinor(remainder)}'}',
        ),
        childrenPadding: const EdgeInsets.fromLTRB(
          Space.md,
          0,
          Space.md,
          Space.md,
        ),
        expandedCrossAxisAlignment: CrossAxisAlignment.start,
        children: [
          _row(
            'Expected income',
            formatMinor(interval['expectedIncomeMinor'] as int),
          ),
          _row(
            'Confirmed income',
            formatMinor(interval['confirmedIncomeMinor'] as int),
          ),
          _row('To set aside', formatMinor(setAside), bold: true),
          for (final p in payables)
            _row(
              '   ${payableTypeLabel('${p['type']}')}',
              formatMinor(p['remainingMinor'] as int),
            ),
          if (planned > 0) _row('   Planned payments', formatMinor(planned)),
          if (carriedOver > 0)
            _row(
              '   Includes carried over from earlier',
              formatMinor(carriedOver),
            ),
          if ((interval['paidMinor'] as int) > 0)
            _row('Already paid', formatMinor(interval['paidMinor'] as int)),
          _row(
            remainder < 0 ? 'Projected shortage' : 'Left to spend after bills',
            formatMinor(remainder.abs()),
            bold: true,
          ),
          const SizedBox(height: Space.sm),
          if (income.isNotEmpty) ...[
            Text('Income', style: text.titleSmall),
            for (final item in income)
              PaydayLineRow.income(item as Map<String, dynamic>),
            const SizedBox(height: Space.sm),
          ],
          Text('Bills and payments', style: text.titleSmall),
          if (obligations.isEmpty) const Text('Nothing due in this period.'),
          for (final item in obligations)
            PaydayLineRow.obligation(item as Map<String, dynamic>),
          if (setAsides.isNotEmpty) ...[
            const SizedBox(height: Space.sm),
            Text('Set aside for planned payments', style: text.titleSmall),
            for (final s in setAsides)
              PaydayLineRow(
                name: '${s['name']}',
                icon: Icons.savings_outlined,
                typeLabel: 'Set-aside',
                date: formatDay(s['on']),
                amountMinor: s['amountMinor'] as int,
                status: s['accumulated'] == true ? 'Set aside so far' : null,
              ),
          ],
          if (shortages.isNotEmpty) ...[
            const SizedBox(height: Space.sm),
            Container(
              width: double.infinity,
              padding: const EdgeInsets.all(Space.sm + 4),
              decoration: BoxDecoration(
                color: Theme.of(context).colorScheme.errorContainer,
                borderRadius: BorderRadius.circular(12),
              ),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  const Text(
                    'Funding gap',
                    style: TextStyle(fontWeight: FontWeight.bold),
                  ),
                  for (final s in shortages)
                    Padding(
                      padding: const EdgeInsets.symmetric(vertical: 2),
                      child: Tooltip(
                        message: '${s['name']}',
                        triggerMode: TooltipTriggerMode.tap,
                        child: Text(
                          '${s['name']} due ${formatDay(s['dueOn'])} is '
                          '${formatMinor(s['shortfallMinor'] as int)} short',
                          maxLines: 2,
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                    ),
                  const SizedBox(height: Space.xs),
                  const Text(
                    'Nothing is paid automatically. Income that arrives after a due date cannot cover it.',
                  ),
                ],
              ),
            ),
          ],
        ],
      ),
    );
  }

  static Widget _row(String label, String value, {bool bold = false}) =>
      Padding(
        padding: const EdgeInsets.symmetric(vertical: 2),
        child: Row(
          children: [
            Expanded(child: Text(label)),
            Text(
              value,
              style: bold ? const TextStyle(fontWeight: FontWeight.bold) : null,
            ),
          ],
        ),
      );
}

/// One compact line in a payday period: a type icon, the name on a single
/// line (full name on tap), the date and status underneath, and the amount
/// on the right. Long names never push the amount onto another line.
class PaydayLineRow extends StatelessWidget {
  const PaydayLineRow({
    super.key,
    required this.name,
    required this.icon,
    required this.typeLabel,
    required this.date,
    required this.amountMinor,
    this.status,
    this.statusColor,
    this.done = false,
  });

  factory PaydayLineRow.income(Map<String, dynamic> item) {
    final status = item['status'];
    final confirmed = status == 'confirmed';
    return PaydayLineRow(
      name: '${item['name']}',
      icon: Icons.south_west,
      typeLabel: 'Income',
      date: formatDay(item['expectedOn']),
      amountMinor:
          (confirmed ? item['confirmedMinor'] : item['expectedMinor']) as int,
      status: switch (status) {
        'confirmed' => 'Received',
        'late' => 'Late, not counted',
        _ => 'Not yet received',
      },
      statusColor: switch (status) {
        'confirmed' => positive,
        'late' => alertRed,
        _ => null,
      },
      done: confirmed,
    );
  }

  factory PaydayLineRow.obligation(Map<String, dynamic> item) {
    final amount = item['amountMinor'] as int;
    final paid = item['paidMinor'] as int;
    final overdue = item['overdue'] == true;
    final carriedOver = item['carriedOver'] == true;
    final debt = '${item['kind']}'.startsWith('Debt');
    final type = item['type'] as String?;
    final fullyPaid = paid >= amount && amount > 0;
    return PaydayLineRow(
      name: '${item['name']}',
      icon: type == 'cards'
          ? Icons.credit_card
          : debt
          ? Icons.account_balance_outlined
          : Icons.receipt_long_outlined,
      typeLabel: type == null
          ? (debt ? 'Debt payment' : 'Bill')
          : payableTypeLabel(type),
      date: formatDay(item['dueOn']),
      amountMinor: amount,
      status: fullyPaid
          ? 'Paid'
          : carriedOver
          ? 'Carried over, overdue${paid > 0 ? ' · ${formatMinor(paid)} paid' : ''}'
          : paid > 0
          ? '${formatMinor(paid)} paid'
          : overdue
          ? 'Overdue'
          : null,
      statusColor: fullyPaid
          ? positive
          : overdue || carriedOver
          ? alertRed
          : null,
      done: fullyPaid,
    );
  }

  final String name;
  final IconData icon;
  final String typeLabel;
  final String date;
  final int amountMinor;
  final String? status;
  final Color? statusColor;
  final bool done;

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    final small = text.bodySmall?.copyWith(
      color: context.colors.onSurfaceVariant,
    );
    return Semantics(
      label:
          '$typeLabel, $name, $date, ${formatMinor(amountMinor)}'
          '${status == null ? '' : ', $status'}',
      excludeSemantics: true,
      child: Padding(
        padding: const EdgeInsets.symmetric(vertical: Space.xs),
        child: Row(
          children: [
            CircleAvatar(
              radius: 14,
              backgroundColor: done
                  ? context.colors.primaryContainer
                  : context.colors.surface,
              child: Icon(
                icon,
                size: 16,
                color: done
                    ? context.colors.primary
                    : context.colors.onSurfaceVariant,
              ),
            ),
            const SizedBox(width: Space.sm + 4),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Tooltip(
                    message: name,
                    triggerMode: TooltipTriggerMode.tap,
                    child: Text(
                      name,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: done
                          ? TextStyle(color: context.colors.onSurfaceVariant)
                          : null,
                    ),
                  ),
                  Text.rich(
                    TextSpan(
                      text: date,
                      children: [
                        if (status != null)
                          TextSpan(
                            text: ' · $status',
                            style: statusColor == null
                                ? null
                                : TextStyle(
                                    color: statusColor == positive
                                        ? context.positiveText
                                        : context.colors.error,
                                  ),
                          ),
                      ],
                    ),
                    style: small,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                  ),
                ],
              ),
            ),
            const SizedBox(width: Space.sm),
            Text(
              formatMinor(amountMinor),
              style: done
                  ? TextStyle(color: context.colors.onSurfaceVariant)
                  : const TextStyle(fontWeight: FontWeight.w600),
            ),
          ],
        ),
      ),
    );
  }
}
