import 'package:flutter/material.dart';

// Budgee Signature palette. Original logo pixels are preserved separately.
const teal = Color(0xFF07574F); // Forest Teal: primary brand colour
const sage = Color(0xFF87BFA5); // Sage Green: secondary actions
const mint = Color(0xFFEFF6F1); // Soft Mint: backgrounds and surfaces
const peach = Color(0xFFFFC5A8); // Peach: accents and highlights
const coral = Color(0xFFFF7865); // Warm Coral: rewards
const alertRed = Color(
  0xFFB3261E,
); // Semantic error; parent brand red is reserved for the signature
const golden = Color(0xFFFFC36F); // Golden Yellow: achievements
const ivory = Color(0xFFFAFCFA); // Warm Ivory: main background
const techCoeurRed = Color(0xFFA4120C);
const ink = Color(0xFF263B38); // Charcoal: text and icons

/// Muted text that still meets WCAG AA (4.5:1) on ivory and white.
const inkMuted = Color(0xFF4F6461);

/// Income and positive amounts. Darker than Sage so it passes AA as text.
const positive = Color(0xFF2E7D5B);

/// Spacing scale. Use these instead of ad hoc values.
abstract final class Space {
  static const xs = 4.0;
  static const sm = 8.0;
  static const md = 16.0;
  static const lg = 24.0;
  static const xl = 32.0;
}

/// Widest content column on tablets and desktop browsers.
const contentMaxWidth = 640.0;

/// Inter ships as a variable font; Poppins headings use bundled static weights.
TextStyle weight(FontWeight w) => TextStyle(
  fontWeight: w,
  fontVariations: [FontVariation('wght', w.value.toDouble())],
);

extension BudgeeColors on BuildContext {
  ColorScheme get colors => Theme.of(this).colorScheme;
  Color get positiveText =>
      colors.brightness == Brightness.dark ? const Color(0xFF9AD8B8) : positive;
  Color get warningText => colors.brightness == Brightness.dark
      ? const Color(0xFFFFCF94)
      : const Color(0xFF805000);
  Color get warningSurface => colors.brightness == Brightness.dark
      ? const Color(0xFF392B1C)
      : const Color(0xFFFFF1DE);
}

ThemeData budgeeTheme({Brightness brightness = Brightness.light}) {
  final dark = brightness == Brightness.dark;
  final foreground = dark ? const Color(0xFFE7F1EB) : ink;
  final muted = dark ? const Color(0xFFB4C8BD) : inkMuted;
  final primary = dark ? const Color(0xFFA4D9C0) : teal;
  final surface = dark ? const Color(0xFF101E1B) : ivory;
  final card = dark ? const Color(0xFF192A25) : Colors.white;
  final container = dark ? const Color(0xFF233F35) : mint;
  final scheme = ColorScheme.fromSeed(seedColor: teal, brightness: brightness)
      .copyWith(
        primary: primary,
        onPrimary: dark ? const Color(0xFF073D35) : Colors.white,
        primaryContainer: container,
        onPrimaryContainer: primary,
        secondary: sage,
        onSecondary: const Color(0xFF102E25),
        secondaryContainer: container,
        onSecondaryContainer: primary,
        tertiary: dark ? const Color(0xFFFFAD9F) : const Color(0xFF9B382A),
        onTertiary: dark ? const Color(0xFF4E160F) : Colors.white,
        tertiaryContainer: dark
            ? const Color(0xFF522F27)
            : const Color(0xFFFFE9DE),
        onTertiaryContainer: dark
            ? const Color(0xFFFFC5B5)
            : const Color(0xFF843A2D),
        error: dark ? const Color(0xFFFFB4AB) : alertRed,
        onError: dark ? const Color(0xFF690005) : Colors.white,
        errorContainer: dark
            ? const Color(0xFF55221E)
            : const Color(0xFFFBE3E3),
        onErrorContainer: dark
            ? const Color(0xFFFFDAD6)
            : const Color(0xFF7B201A),
        surface: surface,
        onSurface: foreground,
        onSurfaceVariant: muted,
        surfaceTint: Colors.transparent,
        surfaceContainerLowest: card,
        surfaceContainerLow: card,
        surfaceContainer: dark ? const Color(0xFF20352D) : mint,
        surfaceContainerHigh: dark
            ? const Color(0xFF294137)
            : const Color(0xFFE2EDE5),
        outline: dark ? const Color(0xFF8DA99A) : const Color(0xFF6B8178),
        outlineVariant: dark
            ? const Color(0xFF3E564B)
            : const Color(0xFFD8E5DC),
      );
  final base = ThemeData(brightness: brightness).textTheme.apply(
    fontFamily: 'Inter',
    fontFamilyFallback: const ['Inter', 'Arial', 'sans-serif'],
    bodyColor: foreground,
    displayColor: foreground,
  );
  // Brand type scale: Display 32-36 ExtraBold, H1 28, H2 22, H3 18 Bold,
  // Body 16, Supporting 14, Caption 12 Medium.
  final text = base.copyWith(
    displaySmall: base.displaySmall!
        .merge(weight(FontWeight.w700))
        .copyWith(
          fontFamily: 'Poppins',
          fontVariations: const [],
          fontSize: 34,
          color: primary,
          height: 1.15,
        ),
    headlineMedium: base.headlineMedium!
        .merge(weight(FontWeight.w700))
        .copyWith(
          fontFamily: 'Poppins',
          fontVariations: const [],
          fontSize: 28,
          color: primary,
        ),
    headlineSmall: base.headlineSmall!
        .merge(weight(FontWeight.w700))
        .copyWith(
          fontFamily: 'Poppins',
          fontVariations: const [],
          fontSize: 22,
          color: primary,
        ),
    titleLarge: base.titleLarge!
        .merge(weight(FontWeight.w700))
        .copyWith(
          fontFamily: 'Poppins',
          fontVariations: const [],
          fontSize: 20,
          color: primary,
        ),
    titleMedium: base.titleMedium!
        .merge(weight(FontWeight.w700))
        .copyWith(
          fontFamily: 'Poppins',
          fontVariations: const [],
          fontSize: 17,
        ),
    titleSmall: base.titleSmall!
        .merge(weight(FontWeight.w700))
        .copyWith(fontSize: 14, color: muted, letterSpacing: 0.2),
    bodyLarge: base.bodyLarge!.copyWith(fontSize: 16),
    bodyMedium: base.bodyMedium!.copyWith(fontSize: 14, height: 1.4),
    bodySmall: base.bodySmall!
        .merge(weight(FontWeight.w500))
        .copyWith(fontSize: 12, color: muted),
    labelLarge: base.labelLarge!.merge(weight(FontWeight.w700)),
    labelMedium: base.labelMedium!.merge(weight(FontWeight.w600)),
  );
  final buttonShape = RoundedRectangleBorder(
    borderRadius: BorderRadius.circular(28),
  );
  final buttonText = text.labelLarge!.copyWith(fontSize: 15);
  return ThemeData(
    useMaterial3: true,
    brightness: brightness,
    fontFamily: 'Inter',
    fontFamilyFallback: const ['Inter', 'Arial', 'sans-serif'],
    colorScheme: scheme,
    scaffoldBackgroundColor: surface,
    textTheme: text,
    appBarTheme: AppBarTheme(
      backgroundColor: surface,
      foregroundColor: primary,
      surfaceTintColor: Colors.transparent,
      scrolledUnderElevation: 0,
      centerTitle: false,
      titleTextStyle: text.titleLarge!.copyWith(
        fontFamily: 'Poppins',
        fontVariations: const [],
        fontSize: 22,
      ),
    ),
    cardTheme: CardThemeData(
      color: card,
      surfaceTintColor: Colors.transparent,
      elevation: 0,
      margin: const EdgeInsets.symmetric(vertical: 6),
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(16),
        side: BorderSide(color: scheme.outlineVariant),
      ),
    ),
    listTileTheme: ListTileThemeData(
      iconColor: primary,
      titleTextStyle: text.bodyLarge!.merge(weight(FontWeight.w600)),
      subtitleTextStyle: text.bodyMedium!.copyWith(color: muted),
      leadingAndTrailingTextStyle: text.bodyLarge!.merge(
        weight(FontWeight.w700),
      ),
    ),
    navigationBarTheme: NavigationBarThemeData(
      backgroundColor: card,
      surfaceTintColor: Colors.transparent,
      indicatorColor: container,
      labelTextStyle: WidgetStateProperty.resolveWith(
        (states) => text.labelMedium!.copyWith(
          color: states.contains(WidgetState.selected) ? primary : muted,
        ),
      ),
      iconTheme: WidgetStateProperty.resolveWith(
        (states) => IconThemeData(
          color: states.contains(WidgetState.selected) ? primary : muted,
        ),
      ),
    ),
    inputDecorationTheme: InputDecorationTheme(
      border: OutlineInputBorder(borderRadius: BorderRadius.circular(12)),
      enabledBorder: OutlineInputBorder(
        borderRadius: BorderRadius.circular(12),
        borderSide: BorderSide(color: scheme.outline),
      ),
      focusedBorder: OutlineInputBorder(
        borderRadius: BorderRadius.circular(12),
        borderSide: BorderSide(color: primary, width: 2),
      ),
      filled: true,
      fillColor: card,
      // Long helper and error messages wrap instead of ending in "...".
      helperMaxLines: 3,
      errorMaxLines: 3,
    ),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        minimumSize: const Size(48, 52),
        backgroundColor: primary,
        foregroundColor: scheme.onPrimary,
        shape: buttonShape,
        textStyle: buttonText,
      ),
    ),
    outlinedButtonTheme: OutlinedButtonThemeData(
      style: OutlinedButton.styleFrom(
        minimumSize: const Size(48, 48),
        foregroundColor: primary,
        side: BorderSide(color: primary),
        shape: buttonShape,
        textStyle: buttonText,
      ),
    ),
    textButtonTheme: TextButtonThemeData(
      style: TextButton.styleFrom(
        minimumSize: const Size(48, 48),
        foregroundColor: primary,
        textStyle: buttonText,
      ),
    ),
    floatingActionButtonTheme: FloatingActionButtonThemeData(
      backgroundColor: container,
      foregroundColor: primary,
      elevation: 2,
      extendedTextStyle: buttonText,
    ),
    dialogTheme: DialogThemeData(
      backgroundColor: card,
      surfaceTintColor: Colors.transparent,
    ),
    chipTheme: ChipThemeData(
      labelStyle: text.labelMedium,
      side: BorderSide.none,
      shape: const StadiumBorder(),
    ),
    dividerTheme: DividerThemeData(color: scheme.outlineVariant, space: 1),
    progressIndicatorTheme: ProgressIndicatorThemeData(
      color: primary,
      linearTrackColor: container,
    ),
  );
}
