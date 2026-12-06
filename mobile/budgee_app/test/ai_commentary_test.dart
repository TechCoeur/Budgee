import 'package:budgee_app/features/debts/ai_commentary.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('hidden when the server has no AI provider', () {
    expect(
      aiCommentaryMode({'available': false, 'enabled': false}),
      AiCommentaryMode.hidden,
    );
  });

  test('asks for consent until the user opts in', () {
    expect(
      aiCommentaryMode({'available': true, 'enabled': false}),
      AiCommentaryMode.optIn,
    );
    expect(
      aiCommentaryMode({'available': true, 'enabled': true}),
      AiCommentaryMode.ready,
    );
  });

  test('shows how many requests are left today', () {
    expect(
      aiUsageLabel({'dailyLimit': 10, 'usedToday': 3}),
      '7 of 10 left today',
    );
    expect(
      aiUsageLabel({'dailyLimit': 10, 'usedToday': 10}),
      'No AI commentary left today',
    );
  });
}
