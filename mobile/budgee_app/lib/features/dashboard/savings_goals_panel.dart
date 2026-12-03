import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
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
                TextField(
                  controller: target,
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  decoration: const InputDecoration(labelText: 'Target in PHP'),
                ),
                TextField(
                  controller: date,
                  decoration: const InputDecoration(
                    labelText: 'Target date YYYY-MM-DD (optional)',
                  ),
                ),
                TextField(
                  controller: planned,
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  decoration: const InputDecoration(
                    labelText: 'Outstanding planned amount in PHP',
                  ),
                ),
                const Text(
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
              const Text(
                'This records money outside your available wallet. It does not transfer money at your bank.',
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
                      '${row['confirmedAt']} · ${row['reason'] ?? ''}',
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
              TextField(
                controller: amount,
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                decoration: const InputDecoration(
                  labelText: 'Amount to restore in PHP',
                ),
              ),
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
                  const Text(
                    'No savings goals yet. Set a target to track progress.',
                  ),
                for (final value in goals)
                  Card(
                    child: Column(
                      children: [
                        ListTile(
                          title: Text(value['name'] as String),
                          subtitle: Text(
                            '${formatMinor(value['savedMinor'] as int)} of '
                            '${formatMinor(value['targetMinor'] as int)} recorded · ${value['status']}'
                            '${value['targetOn'] == null ? '' : ' · Target ${value['targetOn']}'}\n'
                            'Future protection: ${value['status'] == 'Active' ? formatMinor(value['plannedMinor'] as int) : 'Suspended'}',
                          ),
                          onTap: () => _history(value as Map<String, dynamic>),
                        ),
                        LinearProgressIndicator(
                          value:
                              (value['savedMinor'] as int) /
                              (value['targetMinor'] as int),
                        ),
                        Wrap(
                          spacing: 8,
                          children: [
                            TextButton(
                              onPressed: busy
                                  ? null
                                  : () => _contribute(
                                      value as Map<String, dynamic>,
                                    ),
                              child: const Text('Record savings'),
                            ),
                            TextButton(
                              onPressed: busy
                                  ? null
                                  : () => _saveGoal(
                                      value as Map<String, dynamic>,
                                    ),
                              child: const Text('Edit'),
                            ),
                            TextButton(
                              onPressed: busy
                                  ? null
                                  : () =>
                                        _history(value as Map<String, dynamic>),
                              child: const Text('History'),
                            ),
                            if (value['status'] == 'Active')
                              TextButton(
                                onPressed: busy
                                    ? null
                                    : () => _changeStatus(
                                        value as Map<String, dynamic>,
                                        'Suspended',
                                      ),
                                child: const Text('Suspend'),
                              ),
                            if (value['status'] == 'Suspended')
                              TextButton(
                                onPressed: busy
                                    ? null
                                    : () => _changeStatus(
                                        value as Map<String, dynamic>,
                                        'Active',
                                      ),
                                child: const Text('Resume'),
                              ),
                            if (value['status'] != 'Archived')
                              TextButton(
                                onPressed: busy
                                    ? null
                                    : () => _changeStatus(
                                        value as Map<String, dynamic>,
                                        'Archived',
                                      ),
                                child: const Text('Archive'),
                              ),
                          ],
                        ),
                      ],
                    ),
                  ),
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
