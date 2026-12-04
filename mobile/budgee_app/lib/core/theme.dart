import 'package:flutter/material.dart';

// Brand palette from docs/design/designspread.png.
const teal = Color(0xFF28584F); // Forest Teal: primary brand colour
const sage = Color(0xFF83B9A0); // Sage Green: secondary actions
const mint = Color(0xFFB8DDC1); // Soft Mint: backgrounds and surfaces
const peach = Color(0xFFFFC5A8); // Peach: accents and highlights
const coral = Color(0xFFF49A82); // Warm Coral: rewards
const alertRed = Color(0xFFD64545); // TechCoeur Red: key accents and alerts
const golden = Color(0xFFFFC36F); // Golden Yellow: achievements
const ivory = Color(0xFFFFFCF6); // Warm Ivory: main background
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

/// Nunito ships as a variable font, so weights must also set the wght axis.
TextStyle weight(FontWeight w) => TextStyle(
  fontWeight: w,
  fontVariations: [FontVariation('wght', w.value.toDouble())],
);

ThemeData budgeeTheme() {
  final scheme = ColorScheme.fromSeed(seedColor: teal).copyWith(
    primary: teal,
    onPrimary: Colors.white,
    primaryContainer: mint,
    onPrimaryContainer: teal,
    secondary: sage,
    onSecondary: ink,
    secondaryContainer: mint,
    onSecondaryContainer: teal,
    tertiary: coral,
    tertiaryContainer: peach,
    onTertiaryContainer: ink,
    error: alertRed,
    surface: ivory,
    onSurface: ink,
    onSurfaceVariant: inkMuted,
    surfaceTint: Colors.transparent,
    surfaceContainerLowest: Colors.white,
    surfaceContainerLow: Colors.white,
    surfaceContainer: const Color(0xFFF7F3EA),
    surfaceContainerHigh: const Color(0xFFF1EDE3),
    outline: const Color(0xFF8A9A97),
    outlineVariant: const Color(0xFFE4E0D6),
  );
  final base = ThemeData.light().textTheme.apply(
    fontFamily: 'Nunito',
    bodyColor: ink,
    displayColor: ink,
  );
  // Brand type scale: Display 32-36 ExtraBold, H1 28, H2 22, H3 18 Bold,
  // Body 16, Supporting 14, Caption 12 Medium.
  final text = base.copyWith(
    displaySmall: base.displaySmall!
        .merge(weight(FontWeight.w800))
        .copyWith(fontSize: 34, color: teal, height: 1.15),
    headlineMedium: base.headlineMedium!
        .merge(weight(FontWeight.w800))
        .copyWith(fontSize: 28, color: teal),
    headlineSmall: base.headlineSmall!
        .merge(weight(FontWeight.w700))
        .copyWith(fontSize: 22, color: teal),
    titleLarge: base.titleLarge!
        .merge(weight(FontWeight.w700))
        .copyWith(fontSize: 20, color: teal),
    titleMedium: base.titleMedium!
        .merge(weight(FontWeight.w700))
        .copyWith(fontSize: 17),
    titleSmall: base.titleSmall!
        .merge(weight(FontWeight.w700))
        .copyWith(fontSize: 14, color: inkMuted, letterSpacing: 0.2),
    bodyLarge: base.bodyLarge!.copyWith(fontSize: 16),
    bodyMedium: base.bodyMedium!.copyWith(fontSize: 14, height: 1.4),
    bodySmall: base.bodySmall!
        .merge(weight(FontWeight.w500))
        .copyWith(fontSize: 12, color: inkMuted),
    labelLarge: base.labelLarge!.merge(weight(FontWeight.w700)),
    labelMedium: base.labelMedium!.merge(weight(FontWeight.w600)),
  );
  final buttonShape = RoundedRectangleBorder(
    borderRadius: BorderRadius.circular(28),
  );
  final buttonText = text.labelLarge!.copyWith(fontSize: 15);
  return ThemeData(
    useMaterial3: true,
    fontFamily: 'Nunito',
    colorScheme: scheme,
    scaffoldBackgroundColor: ivory,
    textTheme: text,
    appBarTheme: AppBarTheme(
      backgroundColor: ivory,
      foregroundColor: teal,
      surfaceTintColor: Colors.transparent,
      scrolledUnderElevation: 0,
      centerTitle: false,
      titleTextStyle: text.titleLarge!.copyWith(fontSize: 22),
    ),
    cardTheme: CardThemeData(
      color: Colors.white,
      surfaceTintColor: Colors.transparent,
      elevation: 0,
      margin: const EdgeInsets.symmetric(vertical: 6),
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(16),
        side: BorderSide(color: scheme.outlineVariant),
      ),
    ),
    listTileTheme: ListTileThemeData(
      iconColor: teal,
      titleTextStyle: text.bodyLarge!.merge(weight(FontWeight.w600)),
      subtitleTextStyle: text.bodyMedium!.copyWith(color: inkMuted),
      leadingAndTrailingTextStyle: text.bodyLarge!.merge(
        weight(FontWeight.w700),
      ),
    ),
    navigationBarTheme: NavigationBarThemeData(
      backgroundColor: Colors.white,
      surfaceTintColor: Colors.transparent,
      indicatorColor: mint,
      labelTextStyle: WidgetStateProperty.resolveWith(
        (states) => text.labelMedium!.copyWith(
          color: states.contains(WidgetState.selected) ? teal : inkMuted,
        ),
      ),
      iconTheme: WidgetStateProperty.resolveWith(
        (states) => IconThemeData(
          color: states.contains(WidgetState.selected) ? teal : inkMuted,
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
        borderSide: const BorderSide(color: teal, width: 2),
      ),
      filled: true,
      fillColor: Colors.white,
    ),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        minimumSize: const Size(48, 52),
        backgroundColor: teal,
        foregroundColor: Colors.white,
        shape: buttonShape,
        textStyle: buttonText,
      ),
    ),
    outlinedButtonTheme: OutlinedButtonThemeData(
      style: OutlinedButton.styleFrom(
        minimumSize: const Size(48, 48),
        foregroundColor: teal,
        side: const BorderSide(color: teal),
        shape: buttonShape,
        textStyle: buttonText,
      ),
    ),
    textButtonTheme: TextButtonThemeData(
      style: TextButton.styleFrom(
        minimumSize: const Size(48, 48),
        foregroundColor: teal,
        textStyle: buttonText,
      ),
    ),
    floatingActionButtonTheme: FloatingActionButtonThemeData(
      backgroundColor: mint,
      foregroundColor: teal,
      elevation: 2,
      extendedTextStyle: buttonText,
    ),
    dialogTheme: const DialogThemeData(
      backgroundColor: Colors.white,
      surfaceTintColor: Colors.transparent,
    ),
    chipTheme: ChipThemeData(
      labelStyle: text.labelMedium,
      side: BorderSide.none,
      shape: const StadiumBorder(),
    ),
    dividerTheme: DividerThemeData(color: scheme.outlineVariant, space: 1),
    progressIndicatorTheme: const ProgressIndicatorThemeData(
      color: teal,
      linearTrackColor: Color(0xFFE6F1E9),
    ),
  );
}
