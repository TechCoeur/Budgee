import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';

class PlanVersions extends ConsumerStatefulWidget {
  const PlanVersions({required this.forecast, super.key});
  final Map<String, dynamic> forecast;

  @override
  ConsumerState<PlanVersions> createState() => _PlanVersionsState();
}

class _PlanVersionsState extends ConsumerState<PlanVersions> {
  bool busy = false;
  String? error;

  Future<void> _create() async {
    setState(() {
      busy = true;
      error = null;
    });
    try {
      final api = ref.read(apiProvider);
      final end = widget.forecast['horizonEnd'] as String;
      final proposed = await api.write('/plans/proposals?horizonEnd=$end', {});
      if (!mounted) return;
      final snapshot = proposed['snapshot'] as Map<String, dynamic>;
      final accept = await showDialog<bool>(
        context: context,
        builder: (context) => AlertDialog(
          title: const Text('Accept this money plan?'),
          content: Text(
            'Safe to spend: ${formatMinor(snapshot['safeToSpendMinor'] as int)}. '
            'Review upcoming commitments and shortages before accepting. '
            'Expected income is still unconfirmed.',
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context, false),
              child: const Text('Review later'),
            ),
            FilledButton(
              onPressed: () => Navigator.pop(context, true),
              child: const Text('Accept plan'),
            ),
          ],
        ),
      );
      if (accept == true) {
        await api.write('/plans/accept', {
          'proposalId': proposed['id'],
          'inputHash': proposed['inputHash'],
        });
        ref.invalidate(acceptedPlanProvider);
      }
    } on ApiFailure catch (e) {
      if (mounted) setState(() => error = e.message);
      ref.invalidate(forecastProvider);
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  Future<void> _override(
    Map<String, dynamic> accepted,
    Map<String, dynamic> allocation,
  ) async {
    final controller = TextEditingController();
    final reason = TextEditingController();
    try {
      final submitted = await showDialog<bool>(
        context: context,
        builder: (context) => AlertDialog(
          title: const Text('Change confirmed funding'),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Text(
                'Currently ${formatMinor(allocation['confirmedMinor'] as int)} confirmed.',
              ),
              fieldGap,
              TextField(
                controller: controller,
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                decoration: const InputDecoration(
                  labelText: 'New amount in PHP',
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
              child: const Text('Preview'),
            ),
          ],
        ),
      );
      if (submitted != true || !mounted) return;
      int amount;
      try {
        amount = parseMinor(controller.text);
      } on FormatException {
        setState(() => error = 'Enter a valid amount in PHP.');
        return;
      }
      final input = {
        'acceptedId': accepted['id'],
        'inputHash': accepted['inputHash'],
        'obligationId': allocation['obligationId'],
        'confirmedMinor': amount,
        'reason': reason.text.trim(),
      };
      setState(() {
        busy = true;
        error = null;
      });
      final api = ref.read(apiProvider);
      final preview = await api.write('/plans/override-preview', input);
      if (!mounted) return;
      final affected = preview['affected'] as List<dynamic>;
      final confirm = await showDialog<bool>(
        context: context,
        builder: (context) => AlertDialog(
          title: const Text('Confirm funding change?'),
          content: SingleChildScrollView(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  'Confirmed funding: ${formatMinor(preview['before']['confirmedMinor'] as int)} '
                  '→ ${formatMinor(preview['after']['confirmedMinor'] as int)}.',
                ),
                Text(
                  'Shortfall after: ${formatMinor(preview['after']['shortfallMinor'] as int)}.',
                ),
                for (final item in affected)
                  Text(
                    '${_name(accepted, item['obligationId'] as String)} · ${formatDay(item['dueOn'])}: '
                    '${formatMinor(item['shortfallMinor'] as int)} short after this change',
                  ),
                if (preview['createsShortfall'] == true)
                  const Text(
                    'A funding shortfall remains. Review your due dates and discretionary commitments.',
                  ),
                const Text(
                  'This changes your plan only; creditor amounts and payment status stay unchanged.',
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
              child: const Text('Confirm change'),
            ),
          ],
        ),
      );
      if (confirm == true) {
        await api.write('/plans/override-confirm', input);
        ref.invalidate(acceptedPlanProvider);
      }
    } on ApiFailure catch (e) {
      if (mounted) setState(() => error = e.message);
      ref.invalidate(forecastProvider);
    } finally {
      controller.dispose();
      reason.dispose();
      if (mounted) setState(() => busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final state = ref.watch(acceptedPlanProvider);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        if (error != null)
          Text(
            error!,
            style: TextStyle(color: Theme.of(context).colorScheme.error),
          ),
        state.when(
          loading: () => const LinearProgressIndicator(),
          error: (e, _) =>
              ErrorNotice(e, retry: () => ref.invalidate(acceptedPlanProvider)),
          data: (accepted) => SectionCard(
            children: [
              if (accepted == null)
                const Text(
                  'No accepted plan yet. Review the forecast and accept a version.',
                ),
              if (accepted != null) ...[
                Text(
                  'Accepted ${formatMoment(accepted['createdAt'])}',
                  style: Theme.of(context).textTheme.titleMedium,
                ),
                Text(
                  'Version ${'${accepted['id']}'.split('-').first}',
                  style: Theme.of(context).textTheme.bodySmall,
                ),
                const SizedBox(height: Space.sm),
                if (accepted['status'] == 'stale')
                  Padding(
                    padding: const EdgeInsets.only(bottom: Space.sm),
                    child: Text(
                      'This accepted plan is stale. Create an updated plan before changing funding.',
                      style: TextStyle(
                        color: Theme.of(context).colorScheme.error,
                      ),
                    ),
                  ),
                Text(
                  'Refresh and create a new version after your money or commitments change.',
                  style: Theme.of(context).textTheme.bodySmall,
                ),
                for (final item
                    in (accepted['snapshot']['funding'] as List<dynamic>? ??
                        []))
                  ListTile(
                    contentPadding: EdgeInsets.zero,
                    title: Text(
                      [
                        if (item['dueOn'] != null) formatDay(item['dueOn']),
                        _name(accepted, item['obligationId'] as String),
                      ].join(' · '),
                    ),
                    subtitle: Text(
                      'Confirmed ${formatMinor(item['confirmedMinor'] as int)} · '
                      'Shortfall ${formatMinor(item['shortfallMinor'] as int)}',
                    ),
                    trailing: const Icon(Icons.edit_outlined),
                    onTap: busy || accepted['status'] == 'stale'
                        ? null
                        : () =>
                              _override(accepted, item as Map<String, dynamic>),
                  ),
              ],
              const SizedBox(height: Space.md),
              SizedBox(
                width: double.infinity,
                child: FilledButton(
                  onPressed: busy ? null : _create,
                  child: Text(
                    accepted == null
                        ? 'Review and accept plan'
                        : 'Create updated plan',
                  ),
                ),
              ),
            ],
          ),
        ),
      ],
    );
  }

  String _name(Map<String, dynamic> accepted, String id) {
    final lines = accepted['snapshot']['timeline'] as List<dynamic>? ?? [];
    for (final line in lines) {
      if (line['id'] == id) return line['name'] as String;
    }
    return 'Planned payment';
  }
}
