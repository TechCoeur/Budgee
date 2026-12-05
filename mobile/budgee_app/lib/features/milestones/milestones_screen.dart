import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/dates.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';

/// BG-38 milestones. Private, count-based acknowledgements of verified
/// actions. Opening the screen asks the API to evaluate (idempotent).
class MilestonesScreen extends ConsumerStatefulWidget {
  const MilestonesScreen({super.key});
  @override
  ConsumerState<MilestonesScreen> createState() => _MilestonesScreenState();
}

class _MilestonesScreenState extends ConsumerState<MilestonesScreen> {
  late Future<Map<String, dynamic>> _load = _fetch();

  Future<Map<String, dynamic>> _fetch() async {
    final api = ref.read(apiProvider);
    await api.write('/milestones/evaluate', {});
    return await api.get('/milestones') as Map<String, dynamic>;
  }

  void _reload() {
    final next = _fetch();
    setState(() {
      _load = next;
    });
  }

  Future<void> _setEnabled(bool enabled) async {
    try {
      await ref.read(apiProvider).write('/milestone-settings', {
        'enabled': enabled,
      }, method: 'PUT');
      _reload();
    } catch (_) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('Could not save. Try again.')),
      );
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Milestones')),
    body: FutureBuilder<Map<String, dynamic>>(
      future: _load,
      builder: (context, snapshot) {
        if (snapshot.hasError) {
          return ErrorNotice(snapshot.error!, retry: _reload);
        }
        if (!snapshot.hasData) {
          return const Center(child: CircularProgressIndicator());
        }
        return MilestonesView(snapshot.data!, onEnabled: _setEnabled);
      },
    ),
  );
}

class MilestonesView extends StatelessWidget {
  const MilestonesView(this.summary, {required this.onEnabled, super.key});
  final Map<String, dynamic> summary;
  final ValueChanged<bool> onEnabled;

  @override
  Widget build(BuildContext context) {
    final enabled = summary['enabled'] as bool;
    final progress = summary['progress'] as Map<String, dynamic>;
    final earned = (summary['earned'] as List<dynamic>)
        .cast<Map<String, dynamic>>();
    final nextOnTime = progress['nextOnTimeTarget'] as int?;
    final nextSaving = progress['nextContributionTarget'] as int?;
    return ListView(
      padding: const EdgeInsets.all(Space.md),
      children: [
        SwitchListTile(
          contentPadding: EdgeInsets.zero,
          title: const Text('Show milestones'),
          subtitle: const Text('Private to you. Turn off any time.'),
          value: enabled,
          onChanged: onEnabled,
        ),
        if (summary['paused'] == true)
          Card(
            child: ListTile(
              leading: Icon(Icons.info_outline, color: context.colors.error),
              title: const Text('Covering your bills comes first'),
              subtitle: Text('${summary['pausedReason']}'),
            ),
          ),
        const SectionHeading('Your progress'),
        _ProgressTile(
          icon: Icons.event_available_outlined,
          title: _count(
            progress['onTimePayments'],
            'bill paid on time',
            'bills paid on time',
          ),
          detail: nextOnTime == null
              ? 'Every on-time payment keeps your plan steady.'
              : 'Next milestone at $nextOnTime.',
        ),
        _ProgressTile(
          icon: Icons.trending_down_outlined,
          title: _count(
            progress['clearedDebts'],
            'debt paid off',
            'debts paid off',
          ),
          detail: '${progress['openDebts']} still open.',
        ),
        _ProgressTile(
          icon: Icons.savings_outlined,
          title: _count(
            progress['savingsContributions'],
            'savings contribution',
            'savings contributions',
          ),
          detail: nextSaving == null
              ? 'Small, regular amounts add up.'
              : 'Next milestone at $nextSaving.',
        ),
        _ProgressTile(
          icon: Icons.flag_outlined,
          title: _count(
            progress['reachedGoals'],
            'savings goal reached',
            'savings goals reached',
          ),
          detail: '${progress['activeGoals']} goals in progress.',
        ),
        if (enabled) ...[
          const SectionHeading('Milestones reached'),
          if (earned.isEmpty)
            const Text(
              'Your first milestone comes with your first bill paid on time or your first savings contribution.',
            )
          else
            for (final m in earned)
              Card(
                child: ListTile(
                  leading: Icon(
                    Icons.emoji_events_outlined,
                    color: context.warningText,
                  ),
                  title: Text(m['title'] as String),
                  subtitle: Text(formatDay(m['earnedOn'])),
                ),
              ),
        ],
        ExpansionTile(
          tilePadding: EdgeInsets.zero,
          title: const Text('How milestones work'),
          children: [
            for (final line in (summary['rules'] as List<dynamic>))
              ListTile(dense: true, title: Text('$line')),
          ],
        ),
      ],
    );
  }
}

String _count(Object? n, String one, String many) =>
    '$n ${n == 1 ? one : many}';

class _ProgressTile extends StatelessWidget {
  const _ProgressTile({
    required this.icon,
    required this.title,
    required this.detail,
  });
  final IconData icon;
  final String title, detail;
  @override
  Widget build(BuildContext context) => Card(
    child: ListTile(
      leading: Icon(icon),
      title: Text(title),
      subtitle: Text(detail),
    ),
  );
}
