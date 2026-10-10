import 'package:flutter/material.dart';

const teal = Color(0xFF28584F);
const mint = Color(0xFFB8DDC1);
const ivory = Color(0xFFFFFCF6);
const ink = Color(0xFF263B38);
ThemeData budgeeTheme() => ThemeData(
  useMaterial3: true,
  fontFamily: 'Nunito',
  colorScheme: ColorScheme.fromSeed(
    seedColor: teal,
    surface: ivory,
    error: const Color(0xFFD64545),
  ),
  scaffoldBackgroundColor: ivory,
  textTheme: ThemeData.light().textTheme.apply(
    fontFamily: 'Nunito',
    bodyColor: ink,
    displayColor: teal,
  ),
  appBarTheme: const AppBarTheme(backgroundColor: ivory, foregroundColor: teal),
  inputDecorationTheme: const InputDecorationTheme(
    border: OutlineInputBorder(),
    filled: true,
    fillColor: Colors.white,
  ),
  filledButtonTheme: FilledButtonThemeData(
    style: FilledButton.styleFrom(
      minimumSize: const Size(48, 52),
      backgroundColor: teal,
    ),
  ),
);
