import 'package:flutter/material.dart';

import '../bills/bills_screen.dart';
import '../planned/planned_payments_screen.dart';

import '../../core/branding.dart';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/dates.dart';
import '../../core/money.dart';
import '../../core/providers.dart';
import '../../core/theme.dart';
import '../../core/widgets.dart';
import '../payments/obligation_actions.dart';
import '../records/records_screen.dart';
import '../onboarding/wallet_settings_screen.dart';
import '../privacy/privacy_screen.dart';
import '../authentication/pin_screens.dart';
import '../cards/cards_screen.dart';
import 'payday_plan.dart';
import 'plan_versions.dart';
import 'savings_goals_panel.dart';
import '../reports/weekly_reports_screen.dart';
import '../reminders/notices_screen.dart';
import '../milestones/milestones_screen.dart';
import '../affordability/affordability_screen.dart';
import '../debt_strategy/debt_strategy_screen.dart';
import '../help/user_guide_screen.dart';

class MoneyHome extends ConsumerStatefulWidget {
  const MoneyHome({super.key});
  @override
  ConsumerState<MoneyHome> createState() => _MoneyHomeState();
}

class _MoneyHomeState extends ConsumerState<MoneyHome> {
  int _tab = 0;
  String? _lastCalculatedAt;
  @override
  Widget build(BuildContext context) {
    // Keep the plan loaded while another tab is open, so coming back to Home or Plan shows it
    // at once instead of fetching it again. Money changes still refresh it (refreshFinancials).
    final forecast = ref.watch(forecastProvider);
    return _scaffold(context, forecast);
  }

  Widget _scaffold(
    BuildContext context,
    AsyncValue<Map<String, dynamic>> forecast,
  ) => Scaffold(
    appBar: AppBar(
      title: Text(
        [
          'My money plan',
          'Payment plan',
          'Room for savings',
          'Financial data',
          'More',
        ][_tab],
      ),
      actions: [
        const NoticesButton(),
        IconButton(
          tooltip: 'Refresh money plan',
          onPressed: () {
            refreshFinancials(ref);
            ref.invalidate(noticesProvider);
          },
          icon: const Icon(Icons.refresh),
        ),
      ],
    ),
    bottomNavigationBar: NavigationBar(
      selectedIndex: _tab,
      onDestinationSelected: (i) => setState(() => _tab = i),
      destinations: const [
        NavigationDestination(icon: Icon(Icons.home_outlined), label: 'Home'),
        NavigationDestination(
          icon: Icon(Icons.calendar_month_outlined),
          label: 'Plan',
        ),
        NavigationDestination(
          icon: Icon(Icons.savings_outlined),
          label: 'Goals',
        ),
        NavigationDestination(
          icon: Icon(Icons.account_balance_wallet_outlined),
          label: 'Finance',
        ),
        NavigationDestination(icon: Icon(Icons.more_horiz), label: 'More'),
      ],
    ),
    body: _tab == 4
        ? _more(context)
        : _tab == 3
        ? _financialData(context)
        : forecast.when(
            loading: () => const Center(child: CircularProgressIndicator()),
            error: (e, s) => Column(
              mainAxisAlignment: MainAxisAlignment.center,
              children: [
                if (_lastCalculatedAt != null)
                  Text(
                    'Plan unavailable. Last calculated ${formatMoment(_lastCalculatedAt)}. Refresh before acting.',
                  ),
                ErrorNotice(e, retry: () => ref.invalidate(forecastProvider)),
              ],
            ),
            data: (plan) {
              _lastCalculatedAt = plan['calculatedAt'] as String?;
              return _plan(context, plan);
            },
          ),
  );
  Widget _more(BuildContext context) => ListView(
    padding: const EdgeInsets.symmetric(vertical: 12),
    children: [
      Card(
        margin: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
        child: Column(
          children: [
            const AboutListTile(
              icon: Icon(Icons.info_outline),
              applicationName: 'Budgee',
              applicationLegalese: 'Thoughtfully built by TechCoeur',
              aboutBoxChildren: [Text(budgeeTagline)],
              child: Text('About Budgee'),
            ),
            const ListTile(
              title: Text('Settings'),
              subtitle: Text('PHP · Asia/Manila'),
              leading: Icon(Icons.settings_outlined),
            ),
            const Divider(indent: 16, endIndent: 16),
            ListTile(
              title: const Text('Help / User Guide'),
              subtitle: const Text('Read or download the Budgee guide'),
              leading: const Icon(Icons.help_outline),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.push(
                context,
                MaterialPageRoute<void>(
                  builder: (_) => const UserGuideScreen(),
                ),
              ),
            ),
            const Divider(indent: 16, endIndent: 16),
            ListTile(
              title: const Text('Wallet preferences'),
              subtitle: const Text(
                'Protected buffer, savings, and cash corrections',
              ),
              leading: const Icon(Icons.tune),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.push(
                context,
                MaterialPageRoute<void>(
                  builder: (_) => const WalletSettingsScreen(),
                ),
              ),
            ),
            const Divider(indent: 16, endIndent: 16),
            ListTile(
              title: const Text('App PIN'),
              subtitle: const Text('Ask for a PIN every time Budgee opens'),
              leading: const Icon(Icons.pin_outlined),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.push(
                context,
                MaterialPageRoute<void>(
                  builder: (_) => const PinSettingsScreen(),
                ),
              ),
            ),
            const Divider(indent: 16, endIndent: 16),
            ListTile(
              title: const Text('Privacy and account'),
              subtitle: const Text(
                'Review your data, export it, or request deletion',
              ),
              leading: const Icon(Icons.privacy_tip_outlined),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.push(
                context,
                MaterialPageRoute<void>(builder: (_) => const PrivacyScreen()),
              ),
            ),
          ],
        ),
      ),
      Card(
        margin: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
        child: ListTile(
          title: const Text('Sign out'),
          leading: const Icon(Icons.logout),
          onTap: () async {
            await ref.read(authenticationProvider.notifier).signOut();
          },
        ),
      ),
      Padding(
        padding: const EdgeInsets.all(24),
        child: const Column(
          children: [
            BudgeeBrand(showTagline: true),
            SizedBox(height: 24),
            TechCoeurSignature(),
          ],
        ),
      ),
    ],
  );

  Widget _financialData(BuildContext context) => ListView(
    padding: const EdgeInsets.symmetric(vertical: 12),
    children: [
      Padding(
        padding: const EdgeInsets.fromLTRB(20, 4, 20, 8),
        child: Text(
          'Add and manage the details that shape your money plan.',
          style: Theme.of(context).textTheme.bodyMedium!
              .copyWith(color: context.colors.onSurfaceVariant),
        ),
      ),
      for (final entry in [
        ('income', 'Income sources', Icons.payments_outlined),
        ('bill', 'Bills & obligations', Icons.bolt_outlined),
        ('debt', 'Debts & loans', Icons.credit_card_outlined),
        ('expense', 'Expenses', Icons.receipt_long_outlined),
      ])
        Card(
          margin: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
          child: ListTile(
            leading: Icon(entry.$3),
            title: Text(entry.$2),
            subtitle: Text(switch (entry.$1) {
              'bill' => 'Utilities, rent, school fees: paid on a schedule',
              'debt' => 'Money you owe, with a balance to pay down',
              _ => 'View or add ${entry.$2.toLowerCase()}',
            }),
            trailing: const Icon(Icons.chevron_right),
            onTap: () => Navigator.push(
              context,
              MaterialPageRoute<void>(
                builder: (_) => entry.$1 == 'bill'
                    ? const BillsScreen()
                    : RecordsScreen(entry.$1),
              ),
            ),
          ),
        ),
      Card(
        margin: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
        child: ListTile(
          leading: const Icon(Icons.savings_outlined),
          title: const Text('Planned payments'),
          subtitle: const Text('Set money aside for an early or bulk payment'),
          trailing: const Icon(Icons.chevron_right),
          onTap: () => Navigator.push(
            context,
            MaterialPageRoute<void>(
              builder: (_) => const PlannedPaymentsScreen(),
            ),
          ),
        ),
      ),
      Card(
        margin: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
        child: ListTile(
          leading: const Icon(Icons.trending_down_outlined),
          title: const Text('Debt payoff plan'),
          subtitle: const Text('Snowball or avalanche order and safe extras'),
          trailing: const Icon(Icons.chevron_right),
          onTap: () => Navigator.push(
            context,
            MaterialPageRoute<void>(builder: (_) => const DebtStrategyScreen()),
          ),
        ),
      ),
      Card(
        margin: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
        child: ListTile(
          leading: const Icon(Icons.insights_outlined),
          title: const Text('Weekly reports'),
          subtitle: const Text('Last week in review and what is coming up'),
          trailing: const Icon(Icons.chevron_right),
          onTap: () => Navigator.push(
            context,
            MaterialPageRoute<void>(
              builder: (_) => const WeeklyReportsScreen(),
            ),
          ),
        ),
      ),
      Card(
        margin: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
        child: ListTile(
          leading: const Icon(Icons.emoji_events_outlined),
          title: const Text('Milestones'),
          subtitle: const Text(
            'Bills on time, debts cleared and savings progress',
          ),
          trailing: const Icon(Icons.chevron_right),
          onTap: () => Navigator.push(
            context,
            MaterialPageRoute<void>(builder: (_) => const MilestonesScreen()),
          ),
        ),
      ),
      Card(
        margin: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
        child: ListTile(
          leading: const Icon(Icons.credit_score_outlined),
          title: const Text('Card spending'),
          subtitle: const Text('Personal caps for credit and debit cards'),
          trailing: const Icon(Icons.chevron_right),
          onTap: () => Navigator.push(
            context,
            MaterialPageRoute<void>(builder: (_) => const CardsScreen()),
          ),
        ),
      ),
    ],
  );
  String _fundingLabel(Map<String, dynamic> allocation) {
    final expected = (allocation['expectedIncome'] as List<dynamic>).fold<int>(
      0,
      (sum, source) => sum + (source['amountMinor'] as int),
    );
    return 'Confirmed: ${formatMinor(allocation['confirmedMinor'] as int)}'
        ' · Reserved: ${formatMinor(allocation['reservedMinor'] as int)}\n'
        'Expected payday: ${formatMinor(expected)}'
        ' · Shortfall: ${formatMinor(allocation['shortfallMinor'] as int)}';
  }

  Widget _plan(BuildContext context, Map<String, dynamic> plan) {
    final shortages = plan['shortages'] as List<dynamic>;
    final timeline = plan['timeline'] as List<dynamic>;
    final obligationNames = <String, String>{
      for (final item in timeline)
        if (item['kind'] != 'ExpectedIncome')
          item['id'] as String: item['name'] as String,
    };
    final breakdown = plan['breakdown'] as Map<String, dynamic>;
    final paydays = timeline.where((item) => item['kind'] == 'ExpectedIncome');
    final funding = <String, Map<String, dynamic>>{
      for (final entry in (plan['funding'] as List<dynamic>? ?? []))
        (entry as Map<String, dynamic>)['obligationId'] as String: entry,
    };
    return RefreshIndicator(
      onRefresh: () async {
        ref.invalidate(forecastProvider);
        await ref.read(forecastProvider.future);
      },
      child: ListView(
        key: ValueKey(_tab),
        padding: const EdgeInsets.fromLTRB(
          Space.md,
          Space.sm,
          Space.md,
          Space.lg,
        ),
        physics: const AlwaysScrollableScrollPhysics(),
        children: [
          Text(
            'Plan as of ${formatDay(plan['asOf'])} · through ${formatDay(plan['horizonEnd'])}',
            style: Theme.of(context).textTheme.bodySmall,
          ),
          if (plan['calculatedAt'] is String)
            Text(
              'Calculated ${formatMoment(plan['calculatedAt'])}',
              style: Theme.of(context).textTheme.bodySmall,
            ),
          const SizedBox(height: 12),
          if (_tab == 0) ...[
            MoneyCard(
              'Safe to spend',
              formatMinor(plan['safeToSpendMinor'] as int),
              'Confirmed money after obligations, buffer, and planned savings.',
              hero: true,
            ),
            Align(
              alignment: Alignment.centerRight,
              child: TextButton.icon(
                icon: const Icon(Icons.shopping_bag_outlined),
                label: const Text('Can I afford this?'),
                onPressed: () => Navigator.push(
                  context,
                  MaterialPageRoute<void>(
                    builder: (_) => const AffordabilityScreen(),
                  ),
                ),
              ),
            ),
            CardPair(
              MoneyCard(
                'Confirmed available money',
                formatMinor(plan['confirmedAvailableMinor'] as int),
                'Expected paydays are shown separately in your plan.',
              ),
              paydays.isEmpty
                  ? null
                  : MoneyCard(
                      'Next expected payday',
                      formatMinor(paydays.first['amountMinor'] as int),
                      '${formatDay(paydays.first['on'])} · Expected, not confirmed cash.',
                    ),
            ),
            if (timeline.isEmpty)
              Card(
                child: Padding(
                  padding: const EdgeInsets.all(16),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        'Build your first money plan',
                        style: Theme.of(context).textTheme.titleMedium,
                      ),
                      const SizedBox(height: 8),
                      const Text(
                        'Add income sources, debts, and essential or other expenses. Then review your upcoming plan here.',
                      ),
                      Align(
                        alignment: Alignment.centerRight,
                        child: TextButton(
                          onPressed: () => setState(() => _tab = 3),
                          child: const Text('Add financial details'),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
          ],
          if (_tab == 1) ...[
            const SizedBox(height: 8),
            const PaydayPlanPanel(),
            const SectionHeading('Accepted plan'),
            PlanVersions(forecast: plan),
          ],
          if (_tab == 2) ...[
            MoneyCard(
              'Additional savings to consider',
              formatMinor(plan['suggestedSavingsMinor'] as int),
              'An estimate after protecting your obligations. You choose whether to save.',
            ),
            MoneyCard(
              'Planned savings protected',
              formatMinor(breakdown['plannedSavingsMinor'] as int),
              'Wallet preference plus active goal allocations. These are virtual protections.',
            ),
            Padding(
              padding: const EdgeInsets.fromLTRB(4, Space.sm, 4, 0),
              child: Text(
                'Additional savings is guidance after protected commitments and earlier shortages. '
                'Only an explicit recorded contribution changes available cash or goal progress. '
                'Budgee does not transfer money.',
                style: Theme.of(context).textTheme.bodySmall,
              ),
            ),
            const SectionHeading('Savings goals'),
            const SavingsGoalsPanel(),
            const SizedBox(height: Space.md),
          ],
          if (shortages.isNotEmpty)
            Card(
              color: Theme.of(context).colorScheme.errorContainer,
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'Your plan has a projected shortage',
                      style: Theme.of(context).textTheme.titleMedium,
                    ),
                    const SizedBox(height: Space.xs),
                    for (final s in shortages)
                      Text(
                        '${formatDay(s['on'])}: ${obligationNames[s['obligationId']] ?? 'Available cash'} '
                        'is ${formatMinor(s['amountMinor'] as int)} short',
                      ),
                    const SizedBox(height: 8),
                    const Text(
                      'Review discretionary expenses and payment dates. A later payday does not cover an earlier due date.',
                    ),
                  ],
                ),
              ),
            ),
          if (_tab == 0)
            ExpansionTile(
              title: const Text('How safe-to-spend is calculated'),
              children: [
                for (final entry in {
                  'reservedMinor': 'Reserved for obligations',
                  'essentialsMinor': 'Unreserved essentials',
                  'debtMinimumsMinor': 'Unreserved debt minimums',
                  'otherExpensesMinor': 'Other planned expenses',
                  'bufferMinor': 'Protected buffer',
                  'plannedSavingsMinor': 'Planned savings',
                }.entries)
                  ListTile(
                    title: Text(entry.value),
                    trailing: Text(formatMinor(breakdown[entry.key] as int)),
                  ),
              ],
            ),
          if (_tab == 1 || (_tab == 0 && timeline.isNotEmpty)) ...[
            const SectionHeading('Upcoming in your plan'),
            if (timeline.isEmpty)
              Padding(
                padding: const EdgeInsets.symmetric(vertical: Space.sm),
                child: Text(
                  'No upcoming items yet. Add income, debts, and expenses from Finance.',
                  style: Theme.of(context).textTheme.bodyMedium!
                      .copyWith(color: context.colors.onSurfaceVariant),
                ),
              ),
            for (final item in timeline)
              _TimelineRow(
                item: item as Map<String, dynamic>,
                funding: funding[item['id']] == null
                    ? null
                    : _fundingLabel(funding[item['id']]!),
                onTap: item['kind'] == 'ExpectedIncome'
                    ? () => Navigator.push(
                        context,
                        MaterialPageRoute<void>(
                          builder: (_) => const RecordsScreen('income'),
                        ),
                      )
                    : () => Navigator.push(
                        context,
                        MaterialPageRoute<void>(
                          builder: (_) => ObligationActions(item),
                        ),
                      ),
              ),
          ],
          const SizedBox(height: 16),
          Card(
            color: context.colors.primaryContainer,
            shape: RoundedRectangleBorder(
              borderRadius: BorderRadius.circular(16),
            ),
            child: Padding(
              padding: const EdgeInsets.all(Space.md),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Icon(
                    Icons.info_outline,
                    color: context.colors.primary,
                    size: 20,
                  ),
                  const SizedBox(width: Space.sm + 4),
                  Expanded(
                    child: Text(
                      (plan['assumptions'] as List<dynamic>).join('\n\n'),
                    ),
                  ),
                ],
              ),
            ),
          ),
        ],
      ),
    );
  }
}

class _TimelineIcon extends StatelessWidget {
  const _TimelineIcon({required this.income});
  final bool income;
  @override
  Widget build(BuildContext context) => ExcludeSemantics(
    child: CircleAvatar(
      radius: 18,
      backgroundColor: income
          ? context.colors.primaryContainer
          : context.colors.tertiaryContainer,
      child: Icon(
        income ? Icons.south_west : Icons.north_east,
        size: 18,
        color: income
            ? context.colors.onPrimaryContainer
            : context.colors.onTertiaryContainer,
      ),
    ),
  );
}

/// One upcoming plan line. The name and amount share the top line so the
/// details underneath get the full card width, even on narrow phones.
class _TimelineRow extends StatelessWidget {
  const _TimelineRow({required this.item, required this.onTap, this.funding});
  final Map<String, dynamic> item;
  final String? funding;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    final income = item['kind'] == 'ExpectedIncome';
    final amount = formatMinor(item['amountMinor'] as int);
    final largeText = MediaQuery.textScalerOf(context).scale(14) >= 28;
    final projected = item['projectedBalanceMinor'] as int;
    return Card(
      child: ListTile(
        contentPadding: const EdgeInsets.fromLTRB(
          Space.md,
          Space.xs,
          Space.md,
          Space.xs,
        ),
        titleAlignment: ListTileTitleAlignment.top,
        leading: _TimelineIcon(income: income),
        title: Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Expanded(
              child: Text(
                item['name'] as String,
                maxLines: largeText ? null : 2,
                overflow: largeText ? null : TextOverflow.ellipsis,
              ),
            ),
            if (!largeText) ...[
              const SizedBox(width: Space.sm),
              Text(
                '${income ? '+' : ''}$amount',
                style: TextStyle(
                  color: income
                      ? context.positiveText
                      : context.colors.onSurface,
                ),
              ),
            ],
          ],
        ),
        subtitle: Padding(
          padding: const EdgeInsets.only(top: 2),
          child: Text.rich(
            TextSpan(
              children: [
                TextSpan(
                  text:
                      '${formatDay(item['on'])} · ${income ? 'Expected income' : 'Planned payment'}\n',
                ),
                const TextSpan(text: 'Projected after: '),
                TextSpan(
                  text: formatMinor(projected),
                  style: projected < 0
                      ? TextStyle(color: context.colors.error)
                      : null,
                ),
                if (funding != null) TextSpan(text: '\n$funding'),
                if (largeText) TextSpan(text: '\nAmount: $amount'),
              ],
            ),
            style: text.bodySmall!.copyWith(fontSize: 13, height: 1.45),
          ),
        ),
        onTap: onTap,
      ),
    );
  }
}
