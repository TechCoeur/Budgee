int parseMinor(String text) {
  final value = text.trim();
  if (!RegExp(r'^\d{1,10}(\.\d{1,2})?$').hasMatch(value)) {
    throw const FormatException('Enter pesos with at most two decimal places.');
  }
  final parts = value.split('.');
  final minor =
      int.parse(parts[0]) * 100 +
      int.parse(parts.length == 1 ? '00' : parts[1].padRight(2, '0'));
  if (minor > 1000000000000) {
    throw const FormatException('Amount is too large.');
  }
  return minor;
}

String formatMinor(int minor) {
  final digits = (minor.abs() ~/ 100).toString();
  final grouped = digits.replaceAllMapped(
    RegExp(r'(\d)(?=(\d{3})+(?!\d))'),
    (m) => '${m[1]},',
  );
  return '${minor < 0 ? '−' : ''}₱$grouped.${(minor.abs() % 100).toString().padLeft(2, '0')}';
}
