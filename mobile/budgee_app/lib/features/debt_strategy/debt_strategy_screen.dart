import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';

/// BG-36 snowball and avalanche guidance. Read-only: it suggests an order
/// and a safe extra amount, and never records a payment.
class DebtStrategyScreen extends ConsumerStatefulWidget {
  const DebtStrategyScreen({super.key});
  @override
  ConsumerState<DebtStrategyScreen> createState() => _DebtStrategyScreenState();
}

class _DebtStrategyScreenState extends ConsumerState<DebtStrategyScreen> {
  String _strategy = 'Snowball';
  final _extra = TextEditingController(text: '0');
  int _extraMinor = 0;
  String? _extraError;
  late Future<Map<String, dynamic>> _load = _fetch();

  Future<Map<String, dynamic>> _fetch() async =>
      await ref
              .read(apiProvider)
              .get(
                '/debts/strategy?strategy=$_strategy&monthlyExtraMinor=$_extraMinor',
              )
          as Map<String, dynamic>;

  void _reload() {
    final next = _fetch();
    setState(() {
      _load = next;
    });
  }

  void _applyExtra() {
    try {
      _extraMinor = parseMinor(_extra.text.isEmpty ? '0' : _extra.text);
      _extraError = null;
      _reload();
    } on FormatException catch (e) {
      setState(() => _extraError = e.message);
    }
  }

  @override
  void dispose() {
    _extra.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Debt payoff plan')),
    body: ListView(
      padding: const EdgeInsets.all(Space.md),
      children: [
        SegmentedButton<String>(
          segments: const [
            ButtonSegment(
              value: 'Snowball',
              label: Text('Snowball'),
              tooltip: 'Smallest balance first',
            ),
            ButtonSegment(
              value: 'Avalanche',
              label: Text('Avalanche'),
              tooltip: 'Highest interest first',
            ),
          ],
          selected: {_strategy},
          onSelectionChanged: (s) {
            _strategy = s.first;
            _reload();
          },
        ),
        const SizedBox(height: Space.sm),
        Text(
          _strategy == 'Snowball'
              ? 'Snowball clears your smallest balance first for quick wins.'
              : 'Avalanche clears your highest interest rate first to pay less interest.',
        ),
        const SizedBox(height: Space.md),
        Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Expanded(
              child: TextField(
                controller: _extra,
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                decoration: InputDecoration(
                  labelText: 'Extra each month for the estimate (₱)',
                  errorText: _extraError,
                ),
                onSubmitted: (_) => _applyExtra(),
              ),
            ),
            const SizedBox(width: Space.sm),
            Padding(
              padding: const EdgeInsets.only(top: Space.sm),
              child: OutlinedButton(
                onPressed: _applyExtra,
                child: const Text('Update'),
              ),
            ),
          ],
        ),
        FutureBuilder<Map<String, dynamic>>(
          future: _load,
          builder: (context, snapshot) {
            if (snapshot.hasError) {
              return ErrorNotice(snapshot.error!, retry: _reload);
            }
            if (!snapshot.hasData) {
              return const Padding(
                padding: EdgeInsets.all(Space.lg),
                child: Center(child: CircularProgressIndicator()),
              );
            }
            return DebtStrategyView(snapshot.data!);
          },
        ),
      ],
    ),
  );
}

class DebtStrategyView extends StatelessWidget {
  const DebtStrategyView(this.plan, {super.key});
  final Map<String, dynamic> plan;

  @override
  Widget build(BuildContext context) {
    final debts = (plan['debts'] as List<dynamic>).cast<Map<String, dynamic>>();
    if (debts.isEmpty) {
      return const Padding(
        padding: EdgeInsets.only(top: Space.lg),
        child: Text('You have no debt balances recorded. Nice work.'),
      );
    }
    final extraNow = plan['suggestedExtraNowMinor'] as int;
    final target = debts.first['name'] as String;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        const SizedBox(height: Space.md),
        MoneyCard(
          'Extra you can safely pay now',
          formatMinor(extraNow),
          extraNow > 0
              ? 'Toward $target. ${plan['safetyReason']}'
              : '${plan['safetyReason']}',
          hero: true,
        ),
        if (plan['projectionAvailable'] == true)
          MoneyCard(
            'Estimated debt-free',
            formatMonth(plan['debtFreeMonth']),
            'About ${plan['debtFreeMonths']} months, with about '
                '${formatMinor(plan['totalInterestMinor'] as int)} interest.',
          )
        else
          const Card(
            child: ListTile(
              leading: Icon(Icons.help_outline),
              title: Text('Payoff dates need more details'),
              subtitle: Text(
                'Add the missing details below to see estimated payoff dates. We do not guess.',
              ),
            ),
          ),
        const SectionHeading('Order for extra payments'),
        for (final debt in debts)
          Card(
            child: ListTile(
              leading: CircleAvatar(child: Text('${debt['order']}')),
              title: Text(debt['name'] as String),
              subtitle: Text(_detail(debt)),
              isThreeLine: (debt['missing'] as List<dynamic>).isNotEmpty,
            ),
          ),
        ExpansionTile(
          tilePadding: EdgeInsets.zero,
          title: const Text('Assumptions'),
          children: [
            for (final line in (plan['assumptions'] as List<dynamic>))
              ListTile(dense: true, title: Text('$line')),
          ],
        ),
      ],
    );
  }

  String _detail(Map<String, dynamic> debt) {
    final rate = debt['annualRateBps'] as int?;
    final parts = [
      formatMinor(debt['balanceMinor'] as int),
      rate == null
          ? 'rate unknown'
          : '${(rate / 100).toStringAsFixed(2)}% a year',
      if (debt['payoffMonth'] != null)
        'paid off about ${formatMonth(debt['payoffMonth'])}',
    ];
    final missing = (debt['missing'] as List<dynamic>).join(' ');
    return parts.join(' · ') + (missing.isEmpty ? '' : '\n$missing');
  }
}
