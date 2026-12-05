import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import 'theme.dart';

/// Include bundled font licenses in About → View licenses on every platform.
void registerBrandFontLicenses() {
  LicenseRegistry.addLicense(() async* {
    for (final entry in {'Poppins': 'poppins', 'Inter': 'inter'}.entries) {
      yield LicenseEntryWithLineBreaks([
        entry.key,
      ], await rootBundle.loadString('assets/fonts/${entry.value}/OFL.txt'));
    }
  });
}

const budgeeTagline = 'A little better with every payday.';

/// Original, unmodified symbol paired with accessible live brand text.
class BudgeeBrand extends StatelessWidget {
  const BudgeeBrand({this.showTagline = false, super.key});
  final bool showTagline;
  @override
  Widget build(BuildContext context) => Column(
    mainAxisSize: MainAxisSize.min,
    children: [
      Semantics(
        label: 'Budgee',
        image: true,
        child: ExcludeSemantics(
          child: Wrap(
            alignment: WrapAlignment.center,
            crossAxisAlignment: WrapCrossAlignment.center,
            spacing: 12,
            children: [
              Image.asset(
                'assets/brand/budgee-symbol.png',
                width: 68,
                height: 68,
              ),
              Text(
                'budgee.',
                style: Theme.of(context).textTheme.headlineMedium,
              ),
            ],
          ),
        ),
      ),
      if (showTagline) ...[
        const SizedBox(height: 12),
        Text(budgeeTagline, textAlign: TextAlign.center),
      ],
    ],
  );
}

/// Parent identity stays subordinate and retains the original logo canvas.
class TechCoeurSignature extends StatelessWidget {
  const TechCoeurSignature({super.key});
  @override
  Widget build(BuildContext context) => Column(
    mainAxisSize: MainAxisSize.min,
    children: [
      Text(
        'Thoughtfully built by',
        style: Theme.of(context).textTheme.bodySmall,
      ),
      const SizedBox(height: 8),
      Semantics(
        label: 'TechCoeur',
        image: true,
        child: ExcludeSemantics(
          child: Wrap(
            alignment: WrapAlignment.center,
            crossAxisAlignment: WrapCrossAlignment.center,
            spacing: 8,
            children: [
              Image.asset('assets/brand/TechCoeur.png', width: 38, height: 32),
              Text(
                'TechCoeur',
                style: Theme.of(context).textTheme.titleMedium!.copyWith(
                  color: context.colors.brightness == Brightness.dark
                      ? const Color(0xFFFFB4AB)
                      : techCoeurRed,
                ),
              ),
            ],
          ),
        ),
      ),
    ],
  );
}
