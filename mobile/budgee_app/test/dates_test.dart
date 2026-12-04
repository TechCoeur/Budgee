import 'package:budgee_app/core/dates.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  final today = DateTime.utc(2026, 12, 4);
  test('formats calendar dates for display', () {
    expect(formatDay('2026-12-15', today: today), 'Tue, 15 Dec');
    expect(formatDay('2027-01-31', today: today), 'Sun, 31 Jan 2027');
    expect(formatDay(null, today: today), 'null');
    expect(formatDay('soon', today: today), 'soon');
  });
  test('formats timestamps in Manila time', () {
    expect(
      formatMoment('2026-12-04T04:00:00Z', today: today),
      '4 Dec, 12:00 PM',
    );
    expect(
      formatMoment('2026-12-03T16:30:00Z', today: today),
      '4 Dec, 12:30 AM',
    );
    expect(
      formatMoment('2025-10-10T01:05:00Z', today: today),
      '10 Oct 2025, 9:05 AM',
    );
  });
}
