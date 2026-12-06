import '../../core/dates.dart';
import '../../core/money.dart';

/// BG-63: whole months from [today] until [endsOn], never negative.
int monthsLeft(DateTime endsOn, DateTime today) {
  var months = (endsOn.year - today.year) * 12 + endsOn.month - today.month;
  if (endsOn.day < today.day) months--;
  return months < 0 ? 0 : months;
}

/// "Ends Mon, 15 Feb 2027 · 3 months left · Balloon payment ₱3,000.00",
/// or null when the debt has no end date.
String? endOfTermSummary(Map<String, dynamic> debt, {DateTime? today}) {
  final raw = debt['endsOn'] as String?;
  final ends = raw == null ? null : DateTime.tryParse(raw);
  if (ends == null) return null;
  final utc8 = DateTime.now().toUtc().add(const Duration(hours: 8));
  final now = today ?? DateTime(utc8.year, utc8.month, utc8.day);
  final left = monthsLeft(ends, now);
  final fee = debt['endFeeMinor'] as int?;
  final ended = ends.isBefore(DateTime(now.year, now.month, now.day));
  return [
    '${ended ? 'Ended' : 'Ends'} ${formatDay(raw, today: now)}',
    if (!ended) left == 1 ? '1 month left' : '$left months left',
    if (fee != null)
      '${debt['endFeeLabel'] ?? 'End-of-term payment'} ${formatMinor(fee)}',
  ].join(' · ');
}
