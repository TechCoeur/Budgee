import 'package:flutter_test/flutter_test.dart';
import 'package:budgee_app/core/money.dart';

void main() {
  test('money is parsed and displayed without binary floating point', () {
    expect(parseMinor('0.01'), 1);
    expect(parseMinor('123.4'), 12340);
    expect(formatMinor(3000000), '₱30,000.00');
    expect(formatMinor(-101), '−₱1.01');
    expect(parseMinor('9999999999.99'), 999999999999);
  });
  test(
    'negative, exponential, excessive precision and huge amounts are rejected',
    () {
      for (final value in [
        '-1',
        '1e3',
        '0.001',
        'NaN',
        '1,000',
        '10000000000000',
      ]) {
        expect(() => parseMinor(value), throwsFormatException);
      }
    },
  );
}
