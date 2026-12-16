import 'package:flutter/material.dart';

import 'branding.dart';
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
          ExcludeSemantics(
            child: Icon(
              Icons.cloud_off_outlined,
              size: 40,
              color: context.colors.onSurfaceVariant,
            ),
          ),
          const SizedBox(height: Space.sm + 4),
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
    final fg = hero ? Colors.white : context.colors.onSurface;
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
              style: text.titleSmall!.copyWith(
                color: hero ? mint : context.colors.onSurfaceVariant,
              ),
            ),
            const SizedBox(height: Space.sm),
            // Large balances shrink to fit instead of wrapping mid-number.
            FittedBox(
              fit: BoxFit.scaleDown,
              alignment: Alignment.centerLeft,
              child: Text(
                amount,
                maxLines: 1,
                style: (hero ? text.displaySmall! : text.headlineSmall!)
                    .copyWith(
                      color: hero ? Colors.white : context.colors.primary,
                    ),
              ),
            ),
            const SizedBox(height: Space.sm),
            Text(
              detail,
              style: text.bodyMedium!.copyWith(
                color: hero
                    ? fg.withValues(alpha: 0.9)
                    : context.colors.onSurfaceVariant,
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

String isoDay(DateTime d) =>
    '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';

/// One date input style for every form: a field holding YYYY-MM-DD text
/// with a calendar button. With [pickerOnly], typing is off and tapping
/// the field opens the calendar.
class DateField extends StatelessWidget {
  const DateField({
    required this.controller,
    required this.label,
    this.firstDate,
    this.lastDate,
    this.validator,
    this.enabled = true,
    this.pickerOnly = false,
    this.onPicked,
    super.key,
  });
  final TextEditingController controller;
  final String label;
  final DateTime? firstDate, lastDate;
  final FormFieldValidator<String>? validator;
  final bool enabled, pickerOnly;
  final ValueChanged<DateTime>? onPicked;

  Future<void> _pick(BuildContext context) async {
    final first = firstDate ?? DateTime(2000);
    final last = lastDate ?? DateTime(2100);
    var initial = DateTime.tryParse(controller.text.trim()) ?? DateTime.now();
    if (initial.isBefore(first)) initial = first;
    if (initial.isAfter(last)) initial = last;
    final picked = await showDatePicker(
      context: context,
      initialDate: initial,
      firstDate: first,
      lastDate: last,
    );
    if (picked == null) return;
    controller.text = isoDay(picked);
    onPicked?.call(picked);
  }

  @override
  Widget build(BuildContext context) => TextFormField(
    controller: controller,
    enabled: enabled,
    readOnly: pickerOnly,
    keyboardType: TextInputType.datetime,
    onTap: pickerOnly ? () => _pick(context) : null,
    validator: validator,
    decoration: InputDecoration(
      labelText: label,
      helperText: pickerOnly ? null : 'YYYY-MM-DD',
      suffixIcon: IconButton(
        tooltip: 'Choose date',
        icon: const Icon(Icons.calendar_today_outlined),
        onPressed: enabled ? () => _pick(context) : null,
      ),
    ),
  );
}

/// A friendly empty or no-results state with the Budgee symbol and an
/// optional action.
class EmptyState extends StatelessWidget {
  const EmptyState({
    required this.title,
    required this.message,
    this.actionLabel,
    this.onAction,
    super.key,
  });
  final String title, message;
  final String? actionLabel;
  final VoidCallback? onAction;
  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    return Center(
      child: SingleChildScrollView(
        padding: const EdgeInsets.all(Space.xl),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            ExcludeSemantics(
              child: const BrandImage(budgeeSymbolAsset, width: 71, height: 72),
            ),
            const SizedBox(height: Space.md),
            Text(title, style: text.titleMedium, textAlign: TextAlign.center),
            const SizedBox(height: Space.sm),
            Text(
              message,
              style: text.bodyMedium!.copyWith(
                color: context.colors.onSurfaceVariant,
              ),
              textAlign: TextAlign.center,
            ),
            if (actionLabel != null && onAction != null) ...[
              const SizedBox(height: Space.lg),
              FilledButton(onPressed: onAction, child: Text(actionLabel!)),
            ],
          ],
        ),
      ),
    );
  }
}

/// Vertical space between stacked form fields, so floating labels never
/// touch the field above.
const fieldGap = SizedBox(height: Space.md);

/// A titled white card for grouping related lines on a screen.
class SectionCard extends StatelessWidget {
  const SectionCard({required this.children, super.key});
  final List<Widget> children;
  @override
  Widget build(BuildContext context) => Card(
    child: Padding(
      padding: const EdgeInsets.all(Space.md),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: children,
      ),
    ),
  );
}
