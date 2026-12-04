import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/dates.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';
import '../reports/weekly_reports_screen.dart';

/// In-app reminders. Text is generic; details load only inside the signed-in app.
final noticesProvider = FutureProvider.autoDispose<List<dynamic>>(
  (ref) async => await ref.watch(apiProvider).get('/notices') as List<dynamic>,
);

final reminderSettingsProvider =
    FutureProvider.autoDispose<Map<String, dynamic>>(
      (ref) async =>
          await ref.watch(apiProvider).get('/reminder-settings')
              as Map<String, dynamic>,
    );

/// App bar bell with the unread count.
class NoticesButton extends ConsumerWidget {
  const NoticesButton({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final unread =
        ref
            .watch(noticesProvider)
            .asData
            ?.value
            .cast<Map<String, dynamic>>()
            .where((n) => n['read'] != true)
            .length ??
        0;
    return IconButton(
      tooltip: unread == 0 ? 'Reminders' : 'Reminders, $unread unread',
      onPressed: () => Navigator.push(
        context,
        MaterialPageRoute<void>(builder: (_) => const NoticesScreen()),
      ),
      icon: Badge(
        isLabelVisible: unread > 0,
        label: Text('$unread'),
        child: const Icon(Icons.notifications_outlined),
      ),
    );
  }
}

class NoticesScreen extends ConsumerWidget {
  const NoticesScreen({super.key});

  IconData _icon(String kind) => switch (kind) {
    'Shortage' => Icons.warning_amber_outlined,
    'WeeklyReportReady' => Icons.insights_outlined,
    _ => Icons.event_outlined,
  };

  Future<void> _mark(WidgetRef ref, String id, String action) async {
    try {
      await ref.read(apiProvider).write('/notices/$id/$action', {});
    } on ApiFailure {
      /* The list refresh below shows the current state. */
    }
    ref.invalidate(noticesProvider);
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final notices = ref.watch(noticesProvider);
    return Scaffold(
      appBar: AppBar(
        title: const Text('Reminders'),
        actions: [
          IconButton(
            tooltip: 'Reminder settings',
            icon: const Icon(Icons.tune),
            onPressed: () => Navigator.push(
              context,
              MaterialPageRoute<void>(
                builder: (_) => const ReminderSettingsScreen(),
              ),
            ),
          ),
        ],
      ),
      body: notices.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (error, _) =>
            ErrorNotice(error, retry: () => ref.invalidate(noticesProvider)),
        data: (rows) {
          if (rows.isEmpty) {
            return const EmptyState(
              title: 'You are all caught up.',
              message:
                  'Payment, shortage and weekly report reminders appear here.',
            );
          }
          return ListView(
            padding: const EdgeInsets.only(bottom: Space.lg),
            children: [
              for (final notice in rows.cast<Map<String, dynamic>>())
                Dismissible(
                  key: ValueKey(notice['id']),
                  onDismissed: (_) =>
                      _mark(ref, notice['id'] as String, 'dismiss'),
                  child: ListTile(
                    leading: Icon(_icon(notice['kind'] as String)),
                    title: Text(
                      notice['title'] as String,
                      style: notice['read'] == true
                          ? null
                          : const TextStyle(fontWeight: FontWeight.w600),
                    ),
                    subtitle: Text(
                      '${notice['message']} · ${formatDay(notice['on'])}',
                    ),
                    trailing: IconButton(
                      tooltip: 'Dismiss',
                      icon: const Icon(Icons.close),
                      onPressed: () =>
                          _mark(ref, notice['id'] as String, 'dismiss'),
                    ),
                    onTap: () async {
                      await _mark(ref, notice['id'] as String, 'read');
                      if (!context.mounted) return;
                      if (notice['kind'] == 'WeeklyReportReady') {
                        await Navigator.push(
                          context,
                          MaterialPageRoute<void>(
                            builder: (_) => const WeeklyReportsScreen(),
                          ),
                        );
                      } else {
                        Navigator.pop(context);
                      }
                    },
                  ),
                ),
            ],
          );
        },
      ),
    );
  }
}

class ReminderSettingsScreen extends ConsumerStatefulWidget {
  const ReminderSettingsScreen({super.key});

  @override
  ConsumerState<ReminderSettingsScreen> createState() =>
      _ReminderSettingsScreenState();
}

class _ReminderSettingsScreenState
    extends ConsumerState<ReminderSettingsScreen> {
  Map<String, dynamic>? _draft;
  String? _error;
  bool _saving = false;

  Future<void> _save(Map<String, dynamic> next) async {
    setState(() {
      _draft = next;
      _saving = true;
      _error = null;
    });
    try {
      await ref
          .read(apiProvider)
          .write('/reminder-settings', next, method: 'PUT');
      ref.invalidate(noticesProvider);
    } on ApiFailure catch (failure) {
      _error = failure.message;
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final settings = ref.watch(reminderSettingsProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Reminder settings')),
      body: settings.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (error, _) => ErrorNotice(
          error,
          retry: () => ref.invalidate(reminderSettingsProvider),
        ),
        data: (loaded) {
          final current = _draft ?? loaded;
          Widget toggle(String key, String title, String subtitle) =>
              SwitchListTile(
                title: Text(title),
                subtitle: Text(subtitle),
                value: current[key] == true,
                onChanged: _saving
                    ? null
                    : (value) => _save({...current, key: value}),
              );
          final lead = current['leadDays'] as int;
          return ListView(
            children: [
              const Padding(
                padding: EdgeInsets.all(Space.md),
                child: Text(
                  'Reminders show inside Budgee only. They never include '
                  'amounts, names or balances.',
                ),
              ),
              toggle(
                'paymentDueEnabled',
                'Payment due',
                'Before an unpaid payment is due',
              ),
              toggle(
                'shortageEnabled',
                'Possible shortage',
                'When your plan may not cover a payment',
              ),
              toggle(
                'weeklyReportEnabled',
                'Weekly report',
                'When last week\'s report is ready',
              ),
              ListTile(
                title: const Text('Remind me'),
                subtitle: Text(
                  lead == 0
                      ? 'On the due date'
                      : '$lead day${lead == 1 ? '' : 's'} before',
                ),
              ),
              Slider(
                value: lead.toDouble(),
                max: 7,
                divisions: 7,
                label: '$lead',
                onChanged: _saving
                    ? null
                    : (value) => setState(
                        () => _draft = {...current, 'leadDays': value.round()},
                      ),
                onChangeEnd: (value) =>
                    _save({...current, 'leadDays': value.round()}),
              ),
              if (_error != null)
                Padding(
                  padding: const EdgeInsets.all(Space.md),
                  child: Text(
                    _error!,
                    style: TextStyle(
                      color: Theme.of(context).colorScheme.error,
                    ),
                  ),
                ),
            ],
          );
        },
      ),
    );
  }
}
