import 'package:flutter/material.dart';

import 'api_client.dart';
import 'theme.dart';

class ErrorNotice extends StatelessWidget {
  const ErrorNotice(this.error, {required this.retry, super.key});
  final Object error;
  final VoidCallback retry;
  @override
  Widget build(BuildContext context) => Center(
    child: Padding(
      padding: const EdgeInsets.all(Space.lg),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            error is ApiFailure
                ? (error as ApiFailure).message
                : 'We could not load this. Try again.',
            textAlign: TextAlign.center,
          ),
          const SizedBox(height: Space.md),
          FilledButton(onPressed: retry, child: const Text('Retry')),
        ],
      ),
    ),
  );
}

/// A headline amount. [hero] is the main number on a screen, shown in
/// Forest Teal with large text; other cards are white and quieter.
class MoneyCard extends StatelessWidget {
  const MoneyCard(
    this.title,
    this.amount,
    this.detail, {
    this.hero = false,
    super.key,
  });
  final String title, amount, detail;
  final bool hero;
  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    final fg = hero ? Colors.white : ink;
    return Card(
      color: hero ? teal : null,
      shape: hero
          ? RoundedRectangleBorder(borderRadius: BorderRadius.circular(20))
          : null,
      child: Padding(
        padding: EdgeInsets.all(hero ? Space.lg : Space.md + 4),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              title,
              style: text.titleSmall!.copyWith(color: hero ? mint : inkMuted),
            ),
            const SizedBox(height: Space.sm),
            Text(
              amount,
              style: (hero ? text.displaySmall! : text.headlineSmall!).copyWith(
                color: hero ? Colors.white : teal,
              ),
            ),
            const SizedBox(height: Space.sm),
            Text(
              detail,
              style: text.bodyMedium!.copyWith(
                color: hero ? fg.withValues(alpha: 0.9) : inkMuted,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

/// Lays out cards side by side when there is room, stacked otherwise
/// (narrow phones or large text).
class CardPair extends StatelessWidget {
  const CardPair(this.first, this.second, {super.key});
  final Widget first;
  final Widget? second;
  @override
  Widget build(BuildContext context) {
    if (second == null) return first;
    return LayoutBuilder(
      builder: (context, constraints) {
        final scale = MediaQuery.textScalerOf(context).scale(14) / 14;
        if (constraints.maxWidth < 420 || scale > 1.3) {
          return Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [first, second!],
          );
        }
        return IntrinsicHeight(
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Expanded(child: first),
              const SizedBox(width: Space.sm),
              Expanded(child: second!),
            ],
          ),
        );
      },
    );
  }
}

/// Section title used above lists.
class SectionHeading extends StatelessWidget {
  const SectionHeading(this.text, {super.key});
  final String text;
  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(top: Space.lg, bottom: Space.sm),
    child: Text(text, style: Theme.of(context).textTheme.titleLarge),
  );
}
