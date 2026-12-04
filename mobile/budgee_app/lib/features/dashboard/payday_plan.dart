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
    return Card(
      child: ExpansionTile(
        initiallyExpanded: current,
        title: Text(paydayPeriodLabel(interval)),
        subtitle: Text(
          '${current ? 'Current period · ' : ''}'
          'Due ${formatMinor(interval['totalDueMinor'] as int)} · '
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
          _row('Total due', formatMinor(interval['totalDueMinor'] as int)),
          if ((interval['paidMinor'] as int) > 0)
            _row('Already paid', formatMinor(interval['paidMinor'] as int)),
          _row(
            remainder < 0 ? 'Projected shortage' : 'Projected remainder',
            formatMinor(remainder.abs()),
            bold: true,
          ),
          const SizedBox(height: Space.sm),
          if (income.isNotEmpty) Text('Income', style: text.titleSmall),
          for (final item in income)
            Text(
              '${formatDay(item['expectedOn'])} · ${item['name']} · '
              '${_incomeStatus(item as Map<String, dynamic>)}',
            ),
          const SizedBox(height: Space.sm),
          Text('Bills and payments', style: text.titleSmall),
          if (obligations.isEmpty) const Text('Nothing due in this period.'),
          for (final item in obligations)
            Text(
              '${formatDay(item['dueOn'])} · ${item['name']} · '
              '${formatMinor(item['amountMinor'] as int)}'
              '${(item['paidMinor'] as int) > 0 ? ' (paid ${formatMinor(item['paidMinor'] as int)})' : ''}'
              '${item['overdue'] == true ? ' · Overdue' : ''}',
            ),
          if (shortages.isNotEmpty) ...[
            const SizedBox(height: Space.sm),
            Container(
              width: double.infinity,
              padding: const EdgeInsets.all(Space.sm + 4),
              color: Theme.of(context).colorScheme.errorContainer,
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  const Text(
                    'Funding gap',
                    style: TextStyle(fontWeight: FontWeight.bold),
                  ),
                  for (final s in shortages)
                    Text(
                      '${s['name']} due ${formatDay(s['dueOn'])} is '
                      '${formatMinor(s['shortfallMinor'] as int)} short',
                    ),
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

  static String _incomeStatus(
    Map<String, dynamic> item,
  ) => switch (item['status']) {
    'confirmed' => 'Received ${formatMinor(item['confirmedMinor'] as int)}',
    'late' =>
      'Expected ${formatMinor(item['expectedMinor'] as int)} · Late, not counted',
    _ =>
      'Expected ${formatMinor(item['expectedMinor'] as int)} · Not yet received',
  };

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
