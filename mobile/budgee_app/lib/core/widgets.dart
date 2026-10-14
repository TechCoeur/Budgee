import 'package:flutter/material.dart';

import 'api_client.dart';

class ErrorNotice extends StatelessWidget {
  const ErrorNotice(this.error, {required this.retry, super.key});
  final Object error;
  final VoidCallback retry;
  @override
  Widget build(BuildContext context) => Center(
    child: Padding(
      padding: const EdgeInsets.all(24),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            error is ApiFailure
                ? (error as ApiFailure).message
                : 'We could not load this. Try again.',
          ),
          const SizedBox(height: 16),
          FilledButton(onPressed: retry, child: const Text('Retry')),
        ],
      ),
    ),
  );
}

class MoneyCard extends StatelessWidget {
  const MoneyCard(this.title, this.amount, this.detail, {super.key});
  final String title, amount, detail;
  @override
  Widget build(BuildContext context) => Card(
    child: Padding(
      padding: const EdgeInsets.all(20),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(title),
          const SizedBox(height: 8),
          Text(amount, style: Theme.of(context).textTheme.headlineMedium),
          const SizedBox(height: 8),
          Text(detail),
        ],
      ),
    ),
  );
}
