import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api_client.dart';
import '../../core/money.dart';
import '../../core/widgets.dart';
import '../../core/theme.dart';
import '../../core/providers.dart';

class WalletSettingsScreen extends ConsumerStatefulWidget {
  const WalletSettingsScreen({super.key});

  @override
  ConsumerState<WalletSettingsScreen> createState() => _WalletSettingsState();
}

class _WalletSettingsState extends ConsumerState<WalletSettingsScreen> {
  final _preferencesForm = GlobalKey<FormState>();
  final _adjustmentForm = GlobalKey<FormState>();
  final _buffer = TextEditingController();
  final _savings = TextEditingController();
  final _cash = TextEditingController();
  final _reason = TextEditingController();
  bool _loaded = false;
  bool _savingPreferences = false;
  bool _savingAdjustment = false;
  String? _error;

  String _moneyInput(int minor) =>
      '${minor ~/ 100}.${(minor % 100).toString().padLeft(2, '0')}';

  @override
  void dispose() {
    _buffer.dispose();
    _savings.dispose();
    _cash.dispose();
    _reason.dispose();
    super.dispose();
  }

  Widget _amountField(String label, TextEditingController controller) =>
      TextFormField(
        controller: controller,
        keyboardType: const TextInputType.numberWithOptions(decimal: true),
        decoration: InputDecoration(labelText: label, prefixText: '₱ '),
        validator: (value) {
          try {
            parseMinor(value ?? '');
            return null;
          } on FormatException catch (error) {
            return error.message;
          }
        },
      );

  Future<void> _savePreferences() async {
    if (!_preferencesForm.currentState!.validate()) return;
    setState(() {
      _savingPreferences = true;
      _error = null;
    });
    try {
      await ref.read(apiProvider).write('/me/preferences', {
        'bufferMinor': parseMinor(_buffer.text),
        'plannedSavingsMinor': parseMinor(_savings.text),
      }, method: 'PUT');
      if (mounted) {
        refreshFinancials(ref);
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text('Money plan preferences saved.')),
        );
      }
    } on ApiFailure catch (error) {
      if (mounted) setState(() => _error = error.message);
    } finally {
      if (mounted) setState(() => _savingPreferences = false);
    }
  }

  Future<void> _adjustCash() async {
    if (!_adjustmentForm.currentState!.validate()) return;
    setState(() {
      _savingAdjustment = true;
      _error = null;
    });
    try {
      await ref.read(apiProvider).write('/me/adjustments', {
        'availableMinor': parseMinor(_cash.text),
        'reason': _reason.text.trim(),
      });
      if (mounted) {
        _reason.clear();
        refreshFinancials(ref);
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text('Confirmed cash balance updated.')),
        );
      }
    } on ApiFailure catch (error) {
      if (mounted) setState(() => _error = error.message);
    } finally {
      if (mounted) setState(() => _savingAdjustment = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Wallet preferences')),
    body: ref
        .watch(walletProvider)
        .when(
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (error, stack) => Center(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Text(error.toString()),
                TextButton(
                  onPressed: () => ref.invalidate(walletProvider),
                  child: const Text('Retry'),
                ),
              ],
            ),
          ),
          data: (wallet) {
            if (wallet == null) {
              return const Center(
                child: Text('Set up your starting balance first.'),
              );
            }
            if (!_loaded) {
              _buffer.text = _moneyInput(wallet['bufferMinor'] as int);
              _savings.text = _moneyInput(wallet['plannedSavingsMinor'] as int);
              _cash.text = _moneyInput(wallet['availableMinor'] as int);
              _loaded = true;
            }
            return ListView(
              padding: const EdgeInsets.fromLTRB(16, 8, 16, 24),
              children: [
                MoneyCard(
                  'Confirmed available cash',
                  formatMinor(wallet['availableMinor'] as int),
                  'Budgee currently supports PHP and Asia/Manila. Changing currency is not available, so existing amounts always keep their original meaning.',
                ),
                const SectionHeading('Plan preferences'),
                Form(
                  key: _preferencesForm,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    spacing: Space.md,
                    children: [
                      _amountField('Protected buffer', _buffer),
                      _amountField('Planned savings for this month', _savings),
                      FilledButton(
                        onPressed: _savingPreferences ? null : _savePreferences,
                        child: Text(
                          _savingPreferences ? 'Saving…' : 'Save preferences',
                        ),
                      ),
                    ],
                  ),
                ),
                const SizedBox(height: Space.sm),
                const SectionHeading('Correct confirmed cash'),
                Padding(
                  padding: const EdgeInsets.only(bottom: Space.md),
                  child: Text(
                    'Use this if your recorded cash no longer matches what you actually have. This adds an auditable correction and does not change past income or payments.',
                    style: Theme.of(context).textTheme.bodyMedium!
                        .copyWith(color: context.colors.onSurfaceVariant),
                  ),
                ),
                Form(
                  key: _adjustmentForm,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    spacing: Space.md,
                    children: [
                      _amountField('Confirmed available cash now', _cash),
                      TextFormField(
                        controller: _reason,
                        maxLength: 300,
                        decoration: const InputDecoration(
                          labelText: 'Reason for correction',
                        ),
                        validator: (value) => (value?.trim().length ?? 0) >= 3
                            ? null
                            : 'Enter a short reason for this correction.',
                      ),
                      FilledButton.tonal(
                        onPressed: _savingAdjustment ? null : _adjustCash,
                        child: Text(
                          _savingAdjustment
                              ? 'Saving…'
                              : 'Save cash correction',
                        ),
                      ),
                    ],
                  ),
                ),
                if (_error != null)
                  Padding(
                    padding: const EdgeInsets.only(top: 16),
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
