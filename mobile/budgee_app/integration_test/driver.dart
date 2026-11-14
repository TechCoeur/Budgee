import 'package:integration_test/integration_test_driver.dart';

// Allows attaching the native tests to an already-running test app when the
// Android host log stream cannot discover its VM service.
Future<void> main() => integrationDriver();
