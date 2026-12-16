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

const budgeeSymbolAsset = 'assets/brand/budgee-symbol.png';
const techCoeurAsset = 'assets/brand/TechCoeur.png';

/// An original logo file at a fixed size. The space is kept while the file
/// loads, so text never jumps when it arrives; it fades in rather than
/// popping, and a failed load leaves the space empty instead of a broken
/// image.
class BrandImage extends StatelessWidget {
  const BrandImage(
    this.asset, {
    required this.width,
    required this.height,
    super.key,
  });
  final String asset;
  final double width, height;
  @override
  Widget build(BuildContext context) => Image.asset(
    asset,
    width: width,
    height: height,
    fit: BoxFit.contain,
    frameBuilder: (context, child, frame, loadedSynchronously) =>
        loadedSynchronously
        ? child
        : AnimatedOpacity(
            opacity: frame == null ? 0 : 1,
            duration: const Duration(milliseconds: 150),
            child: child,
          ),
    errorBuilder: (context, error, stack) =>
        SizedBox(width: width, height: height),
  );
}

/// Starts loading the logos when the app opens, so sign-in, empty states
/// and More show them with their first frame instead of a moment later.
class BrandImagePrecache extends StatefulWidget {
  const BrandImagePrecache({required this.child, super.key});
  final Widget child;
  @override
  State<BrandImagePrecache> createState() => _BrandImagePrecacheState();
}

class _BrandImagePrecacheState extends State<BrandImagePrecache> {
  var _started = false;
  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_started) return;
    _started = true;
    for (final asset in [budgeeSymbolAsset, techCoeurAsset]) {
      // A failed preload is not an error: BrandImage tries again on screen.
      precacheImage(AssetImage(asset), context, onError: (_, _) {});
    }
  }

  @override
  Widget build(BuildContext context) => widget.child;
}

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
              const BrandImage(budgeeSymbolAsset, width: 68, height: 68),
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
              const BrandImage(techCoeurAsset, width: 38, height: 32),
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
