import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';

/// BG-37 "Can I afford this?". A read-only preview: it never records a
/// payment, reservation or cash change.
class AffordabilityScreen extends ConsumerStatefulWidget {
  const AffordabilityScreen({super.key, this.today});

  /// Manila calendar day, injectable for tests.
  final DateTime? today;
  @override
  ConsumerState<AffordabilityScreen> createState() =>
      _AffordabilityScreenState();
}

class _AffordabilityScreenState extends ConsumerState<AffordabilityScreen> {
  final _form = GlobalKey<FormState>();
  final _amount = TextEditingController();
  late final DateTime _today;
  late final TextEditingController _on;
  bool _busy = false;
  Object? _error;
  Map<String, dynamic>? _response;

  @override
  void initState() {
    super.initState();
    final now =
        widget.today ?? DateTime.now().toUtc().add(const Duration(hours: 8));
    _today = DateTime(now.year, now.month, now.day);
    _on = TextEditingController(text: isoDay(_today));
  }

  @override
  void dispose() {
    _amount.dispose();
    _on.dispose();
    super.dispose();
  }

  Future<void> _check() async {
    if (!_form.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final minor = parseMinor(_amount.text);
      final response =
          await ref
                  .read(apiProvider)
                  .get(
                    '/simulations/affordability?amountMinor=$minor&on=${_on.text.trim()}',
                  )
              as Map<String, dynamic>;
      setState(() => _response = response);
    } catch (e) {
      setState(() => _error = e);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Can I afford this?')),
    body: ListView(
      padding: const EdgeInsets.all(Space.md),
      children: [
        const Text(
          'Try a purchase before you make it. This is only a preview: nothing is saved and your money stays as it is.',
        ),
        const SizedBox(height: Space.md),
        Form(
          key: _form,
          child: Column(
            children: [
              TextFormField(
                controller: _amount,
                decoration: const InputDecoration(
                  labelText: 'Purchase amount (₱)',
                ),
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                validator: (value) {
                  try {
                    if (parseMinor(value ?? '') <= 0) {
                      return 'Enter an amount above zero.';
                    }
                    return null;
                  } on FormatException catch (e) {
                    return e.message;
                  }
                },
              ),
              const SizedBox(height: Space.sm),
              DateField(
                controller: _on,
                label: 'When would you buy it?',
                firstDate: _today,
                lastDate: _today.add(const Duration(days: 30)),
                validator: (value) {
                  final date = DateTime.tryParse(value?.trim() ?? '');
                  if (date == null) return 'Enter a date as YYYY-MM-DD.';
                  if (date.isBefore(_today) ||
                      date.isAfter(_today.add(const Duration(days: 30)))) {
                    return 'Choose a date within the next 30 days.';
                  }
                  return null;
                },
              ),
              const SizedBox(height: Space.md),
              Align(
                alignment: Alignment.centerRight,
                child: FilledButton(
                  onPressed: _busy ? null : _check,
                  child: Text(_busy ? 'Checking…' : 'Check'),
                ),
              ),
            ],
          ),
        ),
        if (_error != null)
          ErrorNotice(_error!, retry: _check)
        else if (_response != null)
          AffordabilityResultView(_response!),
      ],
    ),
  );
}

class AffordabilityResultView extends StatelessWidget {
  const AffordabilityResultView(this.response, {super.key});
  final Map<String, dynamic> response;

  @override
  Widget build(BuildContext context) {
    final result = response['result'] as Map<String, dynamic>;
    final status = result['status'] as String;
    final affected = result['affected'] as List<dynamic>;
    final (title, icon, color) = switch (status) {
      'Safe' => (
        'You can afford this',
        Icons.check_circle_outline,
        context.positiveText,
      ),
      'Constrained' => (
        'Possible, but it uses protected money',
        Icons.info_outline,
        context.colors.onSurface,
      ),
      _ => (
        'This would leave a payment short',
        Icons.warning_amber_rounded,
        context.colors.error,
      ),
    };
    final text = Theme.of(context).textTheme;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        const SizedBox(height: Space.md),
        if (response['acceptedPlan'] == 'stale')
          const Card(
            child: ListTile(
              leading: Icon(Icons.update),
              title: Text('Your accepted plan is out of date'),
              subtitle: Text(
                'This check uses your latest money and commitments. Review your plan to keep it in step.',
              ),
            ),
          ),
        Card(
          child: ListTile(
            leading: Icon(icon, color: color),
            title: Text(title, style: text.titleMedium),
            subtitle: Text(
              'Purchase of ${formatMinor(result['purchaseMinor'] as int)} on ${formatDay(result['purchaseOn'])}',
            ),
          ),
        ),
        CardPair(
          MoneyCard(
            'Safe to spend now',
            formatMinor(result['safeToSpendBeforeMinor'] as int),
            'Before this purchase.',
          ),
          MoneyCard(
            'After this purchase',
            formatMinor(result['safeToSpendAfterMinor'] as int),
            (result['protectedFundsUsedMinor'] as int) > 0
                ? 'Uses ${formatMinor(result['protectedFundsUsedMinor'] as int)} of protected money.'
                : 'Your protected money stays untouched.',
          ),
        ),
        if (affected.isNotEmpty) ...[
          const SectionHeading('What would go short'),
          for (final item in affected.cast<Map<String, dynamic>>())
            Card(
              child: ListTile(
                leading: const Icon(Icons.event_busy_outlined),
                title: Text(item['name'] as String),
                subtitle: Text(
                  '${formatDay(item['on'])} · short by ${formatMinor(item['addedDeficitMinor'] as int)}',
                ),
              ),
            ),
        ],
        const SectionHeading('Why'),
        for (final line in (result['explanation'] as List<dynamic>))
          Padding(
            padding: const EdgeInsets.only(bottom: Space.sm),
            child: Text('$line'),
          ),
        ExpansionTile(
          tilePadding: EdgeInsets.zero,
          title: const Text('Assumptions'),
          children: [
            for (final line in (result['assumptions'] as List<dynamic>))
              ListTile(dense: true, title: Text('$line')),
          ],
        ),
      ],
    );
  }
}
