import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';

class SavingsGoalsPanel extends ConsumerStatefulWidget {
  const SavingsGoalsPanel({super.key});

  @override
  ConsumerState<SavingsGoalsPanel> createState() => _SavingsGoalsPanelState();
}

class _SavingsGoalsPanelState extends ConsumerState<SavingsGoalsPanel> {
  bool busy = false;
  String? error;

  Future<void> _saveGoal([Map<String, dynamic>? goal]) async {
    final name = TextEditingController(text: goal?['name'] as String? ?? '');
    final target = TextEditingController(
      text: goal == null
          ? ''
          : ((goal['targetMinor'] as int) / 100).toStringAsFixed(2),
    );
    final planned = TextEditingController(
      text: goal == null
          ? '0'
          : ((goal['plannedMinor'] as int) / 100).toStringAsFixed(2),
    );
    final date = TextEditingController(
      text: goal?['targetOn'] as String? ?? '',
    );
    try {
      final submit = await showDialog<bool>(
        context: context,
        builder: (context) => AlertDialog(
          title: Text(goal == null ? 'New savings goal' : 'Edit savings goal'),
          content: SingleChildScrollView(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                TextField(
                  controller: name,
                  decoration: const InputDecoration(labelText: 'Goal name'),
                ),
                fieldGap,
                TextField(
                  controller: target,
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  decoration: const InputDecoration(labelText: 'Target in PHP'),
                ),
                fieldGap,
                DateField(controller: date, label: 'Target date (optional)'),
                fieldGap,
                TextField(
                  controller: planned,
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  decoration: const InputDecoration(
                    labelText: 'Outstanding planned amount in PHP',
                  ),
                ),
                fieldGap,
                Text(
                  style: Theme.of(context).textTheme.bodySmall,
                  'Planned money is protected in your forecast. Recording a contribution moves money out of available cash and consumes matching protection; no bank transfer occurs.',
                ),
              ],
            ),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context, false),
              child: const Text('Cancel'),
            ),
            FilledButton(
              onPressed: () => Navigator.pop(context, true),
              child: const Text('Save'),
            ),
          ],
        ),
      );
      if (submit != true || !mounted) return;
      final targetOn = date.text.trim();
      if (targetOn.isNotEmpty &&
          (!RegExp(r'^\d{4}-\d{2}-\d{2}$').hasMatch(targetOn) ||
              DateTime.tryParse(targetOn) == null)) {
        setState(() => error = 'Enter a valid target date as YYYY-MM-DD.');
        return;
      }
      final input = <String, dynamic>{
        'name': name.text.trim(),
        'targetMinor': parseMinor(target.text),
        'plannedMinor': parseMinor(planned.text),
        'targetOn': targetOn.isEmpty ? null : targetOn,
        if (goal != null) 'status': goal['status'],
      };
      await _write(
        goal == null ? '/savings-goals' : '/savings-goals/${goal['id']}',
        input,
        method: goal == null ? 'POST' : 'PUT',
      );
    } on FormatException catch (e) {
      if (mounted) setState(() => error = e.message);
    } finally {
      name.dispose();
      target.dispose();
      planned.dispose();
      date.dispose();
    }
  }

  Future<void> _contribute(Map<String, dynamic> goal) async {
    final amount = TextEditingController();
    try {
      final submit = await showDialog<bool>(
        context: context,
        builder: (context) => AlertDialog(
          title: Text('Record savings for ${goal['name']}'),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              TextField(
                controller: amount,
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                decoration: const InputDecoration(labelText: 'Amount in PHP'),
              ),
              fieldGap,
              Text(
                'This records money outside your available wallet. It does not transfer money at your bank.',
                style: Theme.of(context).textTheme.bodySmall,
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
              child: const Text('Confirm contribution'),
            ),
          ],
        ),
      );
      if (submit != true || !mounted) return;
      final minor = parseMinor(amount.text);
      if (minor == 0) {
        throw const FormatException('Enter an amount above zero.');
      }
      await _write('/savings-goals/${goal['id']}/contributions', {
        'amountMinor': minor,
      });
    } on FormatException catch (e) {
      if (mounted) setState(() => error = e.message);
    } finally {
      amount.dispose();
    }
  }

  Future<void> _changeStatus(Map<String, dynamic> goal, String status) async {
    try {
      final preview = status == 'Suspended'
          ? await ref
                    .read(apiProvider)
                    .get('/savings-goals/${goal['id']}/suspend-preview')
                as Map<String, dynamic>
          : null;
      if (!mounted) return;
      final confirmed = await showDialog<bool>(
        context: context,
        builder: (context) => AlertDialog(
          title: Text('$status ${goal['name']}?'),
          content: Text(
            preview == null
                ? 'Recorded contributions stay in the goal history.'
                : 'Release ${formatMinor(preview['releasedProtectionMinor'] as int)} of future protection. '
                      'Safe to spend: ${formatMinor(preview['currentSafeToSpendMinor'] as int)} '
                      '→ ${formatMinor(preview['afterSafeToSpendMinor'] as int)}. '
                      'Past contributions remain recorded.',
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context, false),
              child: const Text('Cancel'),
            ),
            FilledButton(
              onPressed: () => Navigator.pop(context, true),
              child: Text('Confirm $status'),
            ),
          ],
        ),
      );
      if (confirmed != true) return;
      await _write('/savings-goals/${goal['id']}', {
        'name': goal['name'],
        'targetMinor': goal['targetMinor'],
        'targetOn': goal['targetOn'],
        'plannedMinor': goal['plannedMinor'],
        'status': status,
      }, method: 'PUT');
    } on ApiFailure catch (e) {
      if (mounted) setState(() => error = e.message);
    }
  }

  Future<void> _history(Map<String, dynamic> goal) async {
    try {
      final rows =
          await ref
                  .read(apiProvider)
                  .get('/savings-goals/${goal['id']}/contributions')
              as List<dynamic>;
      if (!mounted) return;
      await showDialog<void>(
        context: context,
        builder: (context) => AlertDialog(
          title: Text('${goal['name']} history'),
          content: SizedBox(
            width: 360,
            child: ListView(
              shrinkWrap: true,
              children: [
                if (rows.isEmpty) const Text('No contributions recorded.'),
                for (final row in rows)
                  ListTile(
                    title: Text(formatMinor(row['amountMinor'] as int)),
                    subtitle: Text(
                      [
                        formatMoment(row['confirmedAt']),
                        if (row['reason'] case final String reason
                            when reason.isNotEmpty)
                          reason,
                      ].join(' · '),
                    ),
                    trailing: row['originalContributionId'] == null
                        ? IconButton(
                            tooltip: 'Correct contribution',
                            icon: const Icon(Icons.undo),
                            onPressed: () {
                              Navigator.pop(context);
                              _correct(row as Map<String, dynamic>);
                            },
                          )
                        : null,
                  ),
              ],
            ),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context),
              child: const Text('Close'),
            ),
          ],
        ),
      );
    } on ApiFailure catch (e) {
      if (mounted) setState(() => error = e.message);
    }
  }

  Future<void> _correct(Map<String, dynamic> contribution) async {
    final amount = TextEditingController();
    final reason = TextEditingController();
    try {
      final submit = await showDialog<bool>(
        context: context,
        builder: (context) => AlertDialog(
          title: const Text('Correct recorded savings'),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Text(
                'Original: ${formatMinor(contribution['amountMinor'] as int)}',
              ),
              fieldGap,
              TextField(
                controller: amount,
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                decoration: const InputDecoration(
                  labelText: 'Amount to restore in PHP',
                ),
              ),
              fieldGap,
              TextField(
                controller: reason,
                decoration: const InputDecoration(labelText: 'Reason'),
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
              child: const Text('Confirm correction'),
            ),
          ],
        ),
      );
      if (submit != true || !mounted) return;
      await _write('/savings-contributions/${contribution['id']}/correct', {
        'amountMinor': parseMinor(amount.text),
        'reason': reason.text.trim(),
      });
    } on FormatException catch (e) {
      if (mounted) setState(() => error = e.message);
    } finally {
      amount.dispose();
      reason.dispose();
    }
  }

  Future<void> _write(
    String path,
    Map<String, dynamic> input, {
    String method = 'POST',
  }) async {
    setState(() {
      busy = true;
      error = null;
    });
    try {
      await ref.read(apiProvider).write(path, input, method: method);
      refreshFinancials(ref);
    } on ApiFailure catch (e) {
      if (mounted) setState(() => error = e.message);
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      if (error != null)
        Text(
          error!,
          style: TextStyle(color: Theme.of(context).colorScheme.error),
        ),
      ref
          .watch(goalsProvider)
          .when(
            loading: () => const LinearProgressIndicator(),
            error: (e, _) =>
                ErrorNotice(e, retry: () => ref.invalidate(goalsProvider)),
            data: (goals) => Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                if (goals.isEmpty)
                  Padding(
                    padding: const EdgeInsets.only(bottom: Space.sm),
                    child: Text(
                      'No savings goals yet. Set a target to track progress.',
                      style: Theme.of(context).textTheme.bodyMedium!
                          .copyWith(color: context.colors.onSurfaceVariant),
                    ),
                  ),
                for (final value in goals)
                  _GoalCard(
                    goal: value as Map<String, dynamic>,
                    busy: busy,
                    onContribute: () => _contribute(value),
                    onEdit: () => _saveGoal(value),
                    onHistory: () => _history(value),
                    onStatus: (status) => _changeStatus(value, status),
                  ),
                const SizedBox(height: Space.sm),
                FilledButton.icon(
                  onPressed: busy ? null : _saveGoal,
                  icon: const Icon(Icons.add),
                  label: const Text('Add savings goal'),
                ),
              ],
            ),
          ),
    ],
  );
}

class _GoalCard extends StatelessWidget {
  const _GoalCard({
    required this.goal,
    required this.busy,
    required this.onContribute,
    required this.onEdit,
    required this.onHistory,
    required this.onStatus,
  });
  final Map<String, dynamic> goal;
  final bool busy;
  final VoidCallback onContribute, onEdit, onHistory;
  final ValueChanged<String> onStatus;

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    final status = goal['status'] as String;
    final saved = goal['savedMinor'] as int;
    final target = goal['targetMinor'] as int;
    return Card(
      child: InkWell(
        borderRadius: BorderRadius.circular(16),
        onTap: onHistory,
        child: Padding(
          padding: const EdgeInsets.fromLTRB(
            Space.md,
            Space.md,
            Space.sm,
            Space.xs,
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Padding(
                padding: const EdgeInsets.only(right: Space.sm),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(goal['name'] as String, style: text.titleMedium),
                    const SizedBox(height: Space.xs),
                    Text(
                      '${formatMinor(saved)} of ${formatMinor(target)} recorded',
                    ),
                    const SizedBox(height: Space.sm),
                    ClipRRect(
                      borderRadius: BorderRadius.circular(4),
                      child: LinearProgressIndicator(
                        minHeight: 8,
                        value: target <= 0 ? 0 : saved / target,
                      ),
                    ),
                    const SizedBox(height: Space.sm),
                    Text(
                      [
                        status,
                        if (goal['targetOn'] != null)
                          'Target ${formatDay(goal['targetOn'])}',
                        'Future protection: ${status == 'Active' ? formatMinor(goal['plannedMinor'] as int) : 'Suspended'}',
                      ].join(' · '),
                      style: text.bodySmall,
                    ),
                  ],
                ),
              ),
              Row(
                children: [
                  // Expanded so the History and more-actions buttons stay on
                  // screen on narrow phones; the label shortens instead.
                  Expanded(
                    child: Align(
                      alignment: AlignmentDirectional.centerStart,
                      child: TextButton.icon(
                        style: TextButton.styleFrom(
                          padding: const EdgeInsets.symmetric(horizontal: 4),
                        ),
                        onPressed: busy ? null : onContribute,
                        icon: const Icon(Icons.add, size: 18),
                        label: const Text(
                          'Record savings',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                    ),
                  ),
                  TextButton(
                    onPressed: busy ? null : onHistory,
                    child: const Text('History'),
                  ),
                  PopupMenuButton<String>(
                    tooltip: 'More goal actions',
                    enabled: !busy,
                    onSelected: (action) =>
                        action == 'Edit' ? onEdit() : onStatus(action),
                    itemBuilder: (_) => [
                      const PopupMenuItem(value: 'Edit', child: Text('Edit')),
                      if (status == 'Active')
                        const PopupMenuItem(
                          value: 'Suspended',
                          child: Text('Suspend'),
                        ),
                      if (status == 'Suspended')
                        const PopupMenuItem(
                          value: 'Active',
                          child: Text('Resume'),
                        ),
                      if (status != 'Archived')
                        const PopupMenuItem(
                          value: 'Archived',
                          child: Text('Archive'),
                        ),
                    ],
                  ),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }
}
