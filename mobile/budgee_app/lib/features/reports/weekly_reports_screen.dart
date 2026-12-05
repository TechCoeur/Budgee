import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';

/// Weekly report snapshots, newest week first.
final weeklyReportsProvider = FutureProvider.autoDispose<List<dynamic>>(
  (ref) async =>
      await ref.watch(apiProvider).get('/reports/weekly') as List<dynamic>,
);

String weekLabel(Map<String, dynamic> report) =>
    '${formatDay(report['weekStart'])} – ${formatDay(report['weekEnd'])}';

class WeeklyReportsScreen extends ConsumerStatefulWidget {
  const WeeklyReportsScreen({super.key});

  @override
  ConsumerState<WeeklyReportsScreen> createState() =>
      _WeeklyReportsScreenState();
}

class _WeeklyReportsScreenState extends ConsumerState<WeeklyReportsScreen> {
  bool _busy = false;
  String? _error;

  Future<void> _generateLatest() async {
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(apiProvider).write('/reports/weekly/latest', {});
      ref.invalidate(weeklyReportsProvider);
    } on ApiFailure catch (failure) {
      _error = failure.message;
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final reports = ref.watch(weeklyReportsProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Weekly reports')),
      body: reports.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (error, _) => ErrorNotice(
          error,
          retry: () => ref.invalidate(weeklyReportsProvider),
        ),
        data: (rows) => ListView(
          padding: const EdgeInsets.only(bottom: Space.lg),
          children: [
            Padding(
              padding: const EdgeInsets.all(Space.md),
              child: Text(
                'Each Monday Budgee summarizes the previous Monday–Sunday '
                'week in Asia/Manila time, using only payments, income and '
                'savings you confirmed.',
                style: Theme.of(context).textTheme.bodyMedium,
              ),
            ),
            if (_error != null)
              Padding(
                padding: const EdgeInsets.symmetric(horizontal: Space.md),
                child: Text(
                  _error!,
                  style: TextStyle(color: Theme.of(context).colorScheme.error),
                ),
              ),
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: Space.md),
              child: OutlinedButton.icon(
                onPressed: _busy ? null : _generateLatest,
                icon: const Icon(Icons.refresh),
                label: const Text("Get last week's report"),
              ),
            ),
            if (rows.isEmpty)
              const EmptyState(
                title: 'No weekly reports yet.',
                message:
                    'Your first report appears after your first full week.',
              ),
            for (final report in rows.cast<Map<String, dynamic>>())
              ListTile(
                title: Text(weekLabel(report)),
                subtitle: Text(
                  'Net spending ${formatMinor(report['netOutflowMinor'] as int)}'
                  ' · ${report['paymentCount']} payments',
                ),
                trailing: const Icon(Icons.chevron_right),
                onTap: () => Navigator.push(
                  context,
                  MaterialPageRoute<void>(
                    builder: (_) => WeeklyReportDetail(report),
                  ),
                ),
              ),
          ],
        ),
      ),
    );
  }
}

class WeeklyReportDetail extends StatelessWidget {
  const WeeklyReportDetail(this.report, {super.key});
  final Map<String, dynamic> report;

  @override
  Widget build(BuildContext context) {
    final detail = report['detail'] as Map<String, dynamic>;
    final projection = detail['projection'] as Map<String, dynamic>;
    final corrections = (detail['corrections'] as List<dynamic>)
        .cast<Map<String, dynamic>>();
    final actions = (detail['nextActions'] as List<dynamic>)
        .cast<Map<String, dynamic>>();
    int amount(String key) => report[key] as int;
    final unallocated = amount('debtUnallocatedMinor');
    return Scaffold(
      appBar: AppBar(title: Text(weekLabel(report))),
      body: ListView(
        padding: const EdgeInsets.only(bottom: Space.lg),
        children: [
          const _Section(
            'What happened',
            'Confirmed activity for this week only.',
          ),
          _Line('Income received', amount('incomeReceivedMinor')),
          _Line('Expense payments', amount('expensePaymentsMinor')),
          _Line('Debt payments', amount('debtPaymentsMinor')),
          _Line('  Principal paid down', amount('debtPrincipalMinor')),
          _Line('  Interest', amount('debtInterestMinor')),
          _Line('  Fees', amount('debtFeesMinor')),
          if (unallocated != 0) _Line('  Split not entered yet', unallocated),
          _Line('Corrections returned', -amount('correctionsMinor')),
          _Line('Net spending', amount('netOutflowMinor'), bold: true),
          _Line('Saved', amount('savingsContributedMinor')),
          if (amount('savingsCorrectedMinor') != 0)
            _Line('Savings corrections', amount('savingsCorrectedMinor')),
          if (corrections.isNotEmpty) ...[
            _Section('Corrections', detail['correctionPolicy'] as String),
            for (final link in corrections)
              ListTile(
                dense: true,
                title: Text(
                  '${link['kind']} of ${link['category'].toString().toLowerCase()} payment',
                ),
                subtitle: Text(
                  'Original paid ${formatDay(link['originalActualOn'])}'
                  '${link['originalInThisWeek'] == true ? ' (this week)' : ''}',
                ),
                trailing: Text('−${formatMinor(link['amountMinor'] as int)}'),
              ),
          ],
          _Section(
            'Coming up (projection)',
            'Expected, not confirmed. As of ${formatDay(projection['asOf'])} '
                'through ${formatDay(projection['through'])}.',
          ),
          _Line('Expected income', projection['expectedIncomeMinor'] as int),
          _Line('Payments due', projection['upcomingObligationsMinor'] as int),
          for (final shortage
              in (projection['shortages'] as List<dynamic>)
                  .cast<Map<String, dynamic>>())
            ListTile(
              dense: true,
              leading: const Icon(Icons.warning_amber_outlined),
              title: Text('Possible shortage on ${formatDay(shortage['on'])}'),
              trailing: Text(formatMinor(shortage['amountMinor'] as int)),
            ),
          const _Section(
            'Next steps',
            'Suggestions only. Nothing changes until you act.',
          ),
          if (actions.isEmpty)
            const ListTile(
              dense: true,
              title: Text('Nothing needs your attention.'),
            ),
          for (final action in actions)
            ListTile(
              dense: true,
              leading: const Icon(Icons.check_circle_outline),
              title: Text(action['message'] as String),
              trailing: Text('${action['count']}'),
            ),
        ],
      ),
    );
  }
}

class _Section extends StatelessWidget {
  const _Section(this.title, this.note);
  final String title;
  final String note;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.fromLTRB(Space.md, Space.lg, Space.md, Space.xs),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(title, style: Theme.of(context).textTheme.titleMedium),
        Text(note, style: Theme.of(context).textTheme.bodySmall),
      ],
    ),
  );
}

class _Line extends StatelessWidget {
  const _Line(this.label, this.minor, {this.bold = false});
  final String label;
  final int minor;
  final bool bold;

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    final base = text.bodyMedium!;
    final style = bold ? base.merge(weight(FontWeight.w700)) : base;
    // A label starting with spaces is a breakdown of the line above.
    final sub = label.startsWith(' ');
    return Padding(
      padding: EdgeInsets.fromLTRB(
        sub ? Space.md + Space.md : Space.md,
        5,
        Space.md,
        5,
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Expanded(
            child: Text(
              label.trimLeft(),
              style: sub
                  ? style.copyWith(color: context.colors.onSurfaceVariant)
                  : style,
            ),
          ),
          const SizedBox(width: Space.sm),
          Text(
            formatMinor(minor),
            style: sub
                ? style.copyWith(color: context.colors.onSurfaceVariant)
                : style,
          ),
        ],
      ),
    );
  }
}
