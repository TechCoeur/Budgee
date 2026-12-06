import 'package:budgee_app/features/debts/end_of_term.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  final today = DateTime(2026, 12, 6);
  test('counts whole months left until the end date', () {
    expect(monthsLeft(DateTime(2027, 3, 6), today), 3);
    expect(monthsLeft(DateTime(2027, 3, 5), today), 2);
    expect(monthsLeft(DateTime(2026, 11, 1), today), 0);
  });

  test('summarises the end date, months left and the end-of-term fee', () {
    expect(
      endOfTermSummary({
        'endsOn': '2027-03-06',
        'endFeeMinor': 300000,
        'endFeeLabel': 'Balloon payment',
      }, today: today),
      'Ends Sat, 6 Mar 2027 · 3 months left · Balloon payment ₱3,000.00',
    );
    expect(
      endOfTermSummary({'endsOn': '2027-01-06'}, today: today),
      'Ends Wed, 6 Jan 2027 · 1 month left',
    );
    expect(endOfTermSummary({'endsOn': null}, today: today), isNull);
  });
}
