import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/money.dart';
import '../../core/providers.dart';
import 'obligation_actions.dart';

class PaymentHistoryScreen extends ConsumerWidget {
  const PaymentHistoryScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final payments = ref.watch(recordsProvider('/payments'));
    final obligations = ref.watch(recordsProvider('/obligations'));
    final corrections = ref.watch(recordsProvider('/payment-corrections'));
    return Scaffold(
      appBar: AppBar(title: const Text('Payment history')),
      body: payments.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (error, _) => Center(child: Text('$error')),
        data: (rows) => obligations.when(
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (error, _) => Center(child: Text('$error')),
          data: (items) => corrections.when(
            loading: () => const Center(child: CircularProgressIndicator()),
            error: (error, _) => Center(child: Text('$error')),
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
              if (history.isEmpty) {
                return const Center(child: Text('No confirmed payments yet.'));
              }
              return ListView.builder(
                itemCount: history.length,
                itemBuilder: (context, index) {
                  final payment = history[index];
                  final item = byId[payment['obligationId']];
                  if (item == null) return const SizedBox.shrink();
                  final corrected = events
                      .cast<Map<String, dynamic>>()
                      .where(
                        (event) => event['originalPaymentId'] == payment['id'],
                      )
                      .fold<int>(
                        0,
                        (sum, event) => sum + (event['amountMinor'] as int),
                      );
                  final net = (payment['amountMinor'] as int) - corrected;
                  return ListTile(
                    title: Text(item['name'] as String),
                    subtitle: Text(
                      'Paid ${payment['actualOn']} · ${corrected == 0 ? 'No correction' : 'Corrected ${formatMinor(corrected)}'}',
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
                },
              );
            },
          ),
        ),
      ),
    );
  }
}
