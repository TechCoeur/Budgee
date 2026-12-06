import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';

/// BG-57: optional AI commentary on the debt payment report. Hidden when the
/// server has no AI provider configured; asks for explicit consent first; the
/// report above it never depends on it.
final aiCommentaryStatusProvider =
    FutureProvider.autoDispose<Map<String, dynamic>>(
      (ref) async =>
          await ref.watch(apiProvider).get('/ai/commentary')
              as Map<String, dynamic>,
    );

enum AiCommentaryMode { hidden, optIn, ready }

AiCommentaryMode aiCommentaryMode(Map<String, dynamic> status) {
  if (status['available'] != true) return AiCommentaryMode.hidden;
  return status['enabled'] == true
      ? AiCommentaryMode.ready
      : AiCommentaryMode.optIn;
}

String aiUsageLabel(Map<String, dynamic> status) {
  final left =
      (status['dailyLimit'] as int) - (status['usedToday'] as int? ?? 0);
  return left <= 0
      ? 'No AI commentary left today'
      : '$left of ${status['dailyLimit']} left today';
}

class AiCommentaryCard extends ConsumerStatefulWidget {
  const AiCommentaryCard({
    required this.debtId,
    required this.from,
    required this.to,
    super.key,
  });
  final String debtId;
  final String from;
  final String to;

  @override
  ConsumerState<AiCommentaryCard> createState() => _AiCommentaryCardState();
}

class _AiCommentaryCardState extends ConsumerState<AiCommentaryCard> {
  Map<String, dynamic>? _result;
  String? _error;
  bool _busy = false;

  @override
  void didUpdateWidget(AiCommentaryCard old) {
    super.didUpdateWidget(old);
    if (old.from != widget.from || old.to != widget.to) {
      _result = null;
      _error = null;
    }
  }

  Future<void> _call(Future<void> Function() action) async {
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await action();
    } on ApiFailure catch (e) {
      _error = e.message;
    } finally {
      ref.invalidate(aiCommentaryStatusProvider);
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _optIn(Map<String, dynamic> status) async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Turn on AI commentary?'),
        content: SingleChildScrollView(
          child: Text(status['wording'] as String),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Not now'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('I agree, turn on'),
          ),
        ],
      ),
    );
    if (ok != true || !mounted) return;
    await _call(
      () => ref.read(apiProvider).write('/ai/consent', {
        'consentVersion': status['currentVersion'],
      }),
    );
  }

  Future<void> _optOut() => _call(() async {
    await ref.read(apiProvider).write('/ai/consent/withdraw', {});
    _result = null;
  });

  Future<void> _ask() => _call(() async {
    _result = await ref.read(apiProvider).slowWrite(
      '/debts/${widget.debtId}/report/commentary',
      {'from': widget.from, 'to': widget.to},
      const Duration(seconds: 75),
    ) as Map<String, dynamic>;
  });

  @override
  Widget build(BuildContext context) {
    final status = ref.watch(aiCommentaryStatusProvider).value;
    if (status == null) return const SizedBox.shrink();
    final mode = aiCommentaryMode(status);
    if (mode == AiCommentaryMode.hidden) return const SizedBox.shrink();
    final muted = Theme.of(context).textTheme.bodySmall
        ?.copyWith(color: context.colors.onSurfaceVariant);
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(Space.md),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                Icon(
                  Icons.auto_awesome_outlined,
                  color: context.colors.primary,
                ),
                const SizedBox(width: Space.sm),
                Expanded(
                  child: Text(
                    'AI commentary (optional)',
                    style: Theme.of(context).textTheme.titleSmall,
                  ),
                ),
              ],
            ),
            const SizedBox(height: Space.sm),
            if (mode == AiCommentaryMode.optIn) ...[
              const Text(
                'Get a short, plain-language read of this report. It is off until you agree to share the report figures with our AI provider. Your name, the debt name, references and receipts are never shared.',
              ),
              const SizedBox(height: Space.sm),
              OutlinedButton(
                onPressed: _busy ? null : () => _optIn(status),
                child: const Text('Review and turn on'),
              ),
            ] else ...[
              if (_result case final r?) ...[
                if (r['declined'] == true)
                  const Text(
                    'The AI could not comment on this report. Your figures above are unaffected.',
                  )
                else
                  Text(r['text'] as String),
                const SizedBox(height: Space.sm),
                Text(r['notice'] as String, style: muted),
                ExpansionTile(
                  tilePadding: EdgeInsets.zero,
                  title: Text('What was shared', style: muted),
                  children: [
                    SelectableText(
                      r['sharedFigures'] as String,
                      style: const TextStyle(
                        fontFamily: 'monospace',
                        fontSize: 12,
                      ),
                    ),
                  ],
                ),
              ],
              Row(
                children: [
                  FilledButton.tonal(
                    onPressed:
                        _busy || status['usedToday'] >= status['dailyLimit']
                        ? null
                        : _ask,
                    child: Text(
                      _result == null ? 'Get AI commentary' : 'Ask again',
                    ),
                  ),
                  const SizedBox(width: Space.sm),
                  Expanded(child: Text(aiUsageLabel(status), style: muted)),
                ],
              ),
              TextButton(
                onPressed: _busy ? null : _optOut,
                child: const Text('Turn off AI commentary'),
              ),
            ],
            if (_busy) const LinearProgressIndicator(),
            if (_error case final message?)
              Padding(
                padding: const EdgeInsets.only(top: Space.sm),
                child: Text(
                  message,
                  style: TextStyle(color: context.colors.error),
                ),
              ),
          ],
        ),
      ),
    );
  }
}
