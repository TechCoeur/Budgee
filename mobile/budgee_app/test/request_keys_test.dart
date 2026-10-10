import 'package:flutter_test/flutter_test.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:budgee_app/core/request_keys.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  setUp(() => FlutterSecureStorage.setMockInitialValues({}));
  test(
    'pending keys survive client restart and are isolated by user/project',
    () async {
      const intent = 'POST /me {"availableMinor":100}';
      final first = await SecureRequestKeys('project.alice')
          .getOrCreate(intent);
      expect(
        await SecureRequestKeys('project.alice').getOrCreate(intent),
        first,
      );
      expect(
        await SecureRequestKeys('project.bob').getOrCreate(intent),
        isNot(first),
      );
      expect(
        await SecureRequestKeys('other-project.alice').getOrCreate(intent),
        isNot(first),
      );
      final persisted = await const FlutterSecureStorage().readAll();
      expect(
        persisted.keys.any((key) => key.contains('availableMinor')),
        false,
      );
      expect(
        persisted.values.every((value) => !value.contains('availableMinor')),
        true,
      );
      await SecureRequestKeys('project.alice').remove(intent);
      expect(
        await SecureRequestKeys('project.alice').getOrCreate(intent),
        isNot(first),
      );
    },
  );
}
