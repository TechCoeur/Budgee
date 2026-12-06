import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';
import 'obligation_actions.dart';

/// Card purchases, refunds and corrections, newest first, with card names.
final cardSpendingProvider =
    FutureProvider.autoDispose<List<Map<String, dynamic>>>((ref) async {
      final api = ref.watch(apiProvider);
      final entries = await api.get('/card-entries') as List<dynamic>;
      final cards = await api.get('/cards') as List<dynamic>;
      final names = <String, String>{
        for (final summary in cards.cast<Map<String, dynamic>>())
          if (summary['card'] case final Map<String, dynamic> card)
            card['id'] as String: card['name'] as String,
      };
      return [
        for (final entry in entries.cast<Map<String, dynamic>>())
          {...entry, 'cardName': names[entry['cardId']] ?? 'Card'},
      ];
    });

String _cardEntryTitle(Map<String, dynamic> entry) {
  final merchant = entry['merchant'] as String?;
  final kind = switch (entry['kind']) {
    'Purchase' => 'Purchase',
    'Refund' => 'Refund',
    'CreditPayment' => 'Card payment',
    'DebitDeposit' => 'Deposit',
    'DebitWithdrawal' => 'Withdrawal',
    'Correction' => 'Correction',
    'ExistingBalance' => 'Existing balance',
    final other => '$other',
  };
  return merchant == null || merchant.isEmpty ? kind : '$kind · $merchant';
}

class PaymentHistoryScreen extends ConsumerWidget {
  const PaymentHistoryScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final payments = ref.watch(recordsProvider('/payments'));
    final obligations = ref.watch(recordsProvider('/obligations'));
    final corrections = ref.watch(recordsProvider('/payment-corrections'));
    final cardSpending = ref.watch(cardSpendingProvider);
    void retry() {
      ref.invalidate(recordsProvider('/payments'));
      ref.invalidate(recordsProvider('/obligations'));
      ref.invalidate(recordsProvider('/payment-corrections'));
      ref.invalidate(cardSpendingProvider);
    }

    return Scaffold(
      appBar: AppBar(title: const Text('Payment history')),
      body: payments.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (error, _) => ErrorNotice(error, retry: retry),
        data: (rows) => obligations.when(
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (error, _) => ErrorNotice(error, retry: retry),
          data: (items) => corrections.when(
            loading: () => const Center(child: CircularProgressIndicator()),
            error: (error, _) => ErrorNotice(error, retry: retry),
            data: (events) {
              final byId = {
                for (final item in items.cast<Map<String, dynamic>>())
                  item['id'] as String: item,
              };
              final history = rows.cast<Map<String, dynamic>>().toList()
                ..sort(
                  (a, b) => (b['confirmedAt'] as String).compareTo(
                    a['confirmedAt'] as String,
                  ),
                );
              final paymentTiles = <Widget>[
                for (final payment in history)
                  if (byId[payment['obligationId']] case final item?)
                    _paymentTile(context, payment, item, events),
              ];
              final card = cardSpending.asData?.value ?? const [];
              final corrected = {
                for (final entry in card)
                  if (entry['kind'] == 'Correction')
                    entry['originalEntryId'] as String?,
              };
              final cardTiles = <Widget>[
                for (final entry in card)
                  if (entry['kind'] != 'Correction')
                    ListTile(
                      title: Text(_cardEntryTitle(entry)),
                      subtitle: Text(
                        '${entry['cardName']} · ${formatDay(entry['actualOn'])}'
                        '${entry['paymentPlan'] == 'Installments' ? ' · ${entry['installmentMonths']} months' : ''}'
                        '${corrected.contains(entry['id']) ? ' · Corrected' : ''}',
                      ),
                      trailing: Text(
                        '${entry['kind'] == 'Refund' || entry['kind'] == 'DebitDeposit' ? '−' : ''}'
                        '${formatMinor(entry['amountMinor'] as int)}',
                      ),
                    ),
              ];
              if (paymentTiles.isEmpty && cardTiles.isEmpty) {
                return const EmptyState(
                  title: 'No confirmed payments yet.',
                  message: 'Payments you confirm and card activity you record will appear here.',
                );
              }
              return ListView(
                padding: const EdgeInsets.only(bottom: Space.lg),
                children: [
                  if (paymentTiles.isNotEmpty) ...[
                    const _Heading('Payments'),
                    ...paymentTiles.map(_boxed),
                  ],
                  if (cardTiles.isNotEmpty) ...[
                    const _Heading('Card spending'),
                    ...cardTiles.map(_boxed),
                  ],
                ],
              );
            },
          ),
        ),
      ),
    );
  }

  static Widget _boxed(Widget tile) => Card(
    margin: const EdgeInsets.symmetric(horizontal: Space.md, vertical: 4),
    child: tile,
  );

  Widget _paymentTile(
    BuildContext context,
    Map<String, dynamic> payment,
    Map<String, dynamic> item,
    List<dynamic> events,
  ) {
    final corrected = events
        .cast<Map<String, dynamic>>()
        .where((event) => event['originalPaymentId'] == payment['id'])
        .fold<int>(0, (sum, event) => sum + (event['amountMinor'] as int));
    final net = (payment['amountMinor'] as int) - corrected;
    return ListTile(
      title: Text(item['name'] as String),
      subtitle: Text(
        'Paid ${formatDay(payment['actualOn'])} · ${corrected == 0 ? 'No correction' : 'Corrected ${formatMinor(corrected)}'}',
      ),
      trailing: Text(formatMinor(net)),
      onTap: () => Navigator.push(
        context,
        MaterialPageRoute<void>(
          builder: (_) => ObligationActions({
            'id': item['id'],
            'name': item['name'],
            'on': item['dueOn'],
            'kind': item['kind'],
            'debtId': item['debtId'],
            'amountMinor': 0,
            'reservedMinor': item['reservedMinor'],
          }),
        ),
      ),
    );
  }
}

class _Heading extends StatelessWidget {
  const _Heading(this.text);
  final String text;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.fromLTRB(Space.md, Space.lg, Space.md, Space.xs),
    child: Text(text, style: Theme.of(context).textTheme.titleSmall),
  );
}
