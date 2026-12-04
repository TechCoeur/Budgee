/// Display helpers for dates. Budgee wallets use Asia/Manila (UTC+8, no
/// daylight saving), matching the offset used when recording entries.
const _manilaOffset = Duration(hours: 8);
const _weekdays = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
const _months = [
  'Jan',
  'Feb',
  'Mar',
  'Apr',
  'May',
  'Jun',
  'Jul',
  'Aug',
  'Sep',
  'Oct',
  'Nov',
  'Dec',
];

DateTime _manilaNow() => DateTime.now().toUtc().add(_manilaOffset);

/// "Mon, 15 Dec", with the year added when it is not the current year.
/// Returns the input unchanged when it is not a date.
String formatDay(Object? isoDate, {DateTime? today}) {
  final text = '$isoDate';
  final date = DateTime.tryParse(text);
  if (isoDate == null || date == null) return text;
  final year = (today ?? _manilaNow()).year;
  return '${_weekdays[date.weekday - 1]}, ${date.day} ${_months[date.month - 1]}'
      '${date.year == year ? '' : ' ${date.year}'}';
}

/// "4 Dec, 12:00 PM" in Manila time, for timestamps such as "updatedAt".
/// Returns the input unchanged when it is not a timestamp.
String formatMoment(Object? isoTimestamp, {DateTime? today}) {
  final text = '$isoTimestamp';
  final parsed = DateTime.tryParse(text);
  if (isoTimestamp == null || parsed == null) return text;
  final local = parsed.toUtc().add(_manilaOffset);
  final year = (today ?? _manilaNow()).year;
  final hour = local.hour % 12 == 0 ? 12 : local.hour % 12;
  final minute = local.minute.toString().padLeft(2, '0');
  return '${local.day} ${_months[local.month - 1]}'
      '${local.year == year ? '' : ' ${local.year}'}'
      ', $hour:$minute ${local.hour < 12 ? 'AM' : 'PM'}';
}
