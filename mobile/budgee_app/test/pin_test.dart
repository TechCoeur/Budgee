import 'package:budgee_app/app.dart';
import 'package:budgee_app/core/api_client.dart';
import 'package:budgee_app/core/authentication.dart';
import 'package:budgee_app/core/providers.dart';
import 'package:budgee_app/features/authentication/pin_screens.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

class FakeAuth extends Authentication {
  int signOuts = 0;
  @override
  AuthSnapshot build() => const AuthSnapshot();
  @override
  Future<void> signOut({String? notice}) async {
    signOuts++;
    state = AuthSnapshot(epoch: state.epoch + 1, notice: notice);
  }
}

class PinApi extends ApiClient {
  PinApi(this.status) : super('https://example.test', () async => 'test');
  Map<String, dynamic> status;
  final writes = <String, Map<String, dynamic>>{};
  ApiFailure? failure;

  @override
  Future<dynamic> get(String path) async => status;

  @override
  Future<dynamic> write(
    String path,
    Map<String, dynamic> body, {
    String method = 'POST',
  }) async {
    writes[path] = body;
    if (failure != null) throw failure!;
    if (path == '/security/pin/verify' || path == '/security/pin') {
      status = {
        ...status,
        'pin': {'set': true, 'unlocked': true, 'promptPending': false},
      };
      return {'unlockToken': 'token-1'};
    }
    if (path == '/security/pin/skip') {
      status = {
        ...status,
        'pin': {'set': false, 'unlocked': true, 'promptPending': false},
      };
    }
    return null;
  }
}

Map<String, dynamic> verified({bool set = false, bool prompt = false}) => {
  'verified': true,
  'pin': {'set': set, 'unlocked': false, 'promptPending': prompt},
};

Future<ProviderContainer> pumpGate(WidgetTester tester, PinApi api) async {
  final container = ProviderContainer(
    overrides: [
      authenticationProvider.overrideWith(FakeAuth.new),
      apiProvider.overrideWith((ref) => api),
      securityStatusProvider.overrideWith(
        (ref) async =>
            await ref.watch(apiProvider).get('/security/session')
                as Map<String, dynamic>,
      ),
      deletionStatusProvider.overrideWith((_) async => 'deleting'),
    ],
  );
  addTearDown(container.dispose);
  await tester.pumpWidget(
    UncontrolledProviderScope(
      container: container,
      child: const MaterialApp(home: SecurityGate()),
    ),
  );
  await tester.pumpAndSettle();
  return container;
}

void main() {
  test('PIN rules match the API', () {
    expect(pinProblem('246810'), isNull);
    expect(pinProblem('111111'), isNotNull);
    expect(pinProblem('123456'), isNotNull);
    expect(pinProblem('654321'), isNotNull);
    expect(pinProblem('1234'), isNotNull);
  });

  testWidgets('a PIN is asked before money screens and unlocks in memory', (
    tester,
  ) async {
    final api = PinApi(verified(set: true));
    final container = await pumpGate(tester, api);
    expect(find.text('Enter your PIN'), findsOne);
    await tester.enterText(find.byKey(const Key('unlock-pin')), '246810');
    await tester.tap(find.text('Unlock'));
    await tester.pumpAndSettle();
    expect(api.writes['/security/pin/verify'], {'pin': '246810'});
    expect(container.read(unlockTokenProvider), 'token-1');
    expect(find.text('Enter your PIN'), findsNothing);
  });

  testWidgets('a wrong PIN shows the tries left and clears the field', (
    tester,
  ) async {
    final api = PinApi(verified(set: true))
      ..failure = const ApiFailure(
        'Wrong PIN. 4 tries left.',
        status: 400,
        code: 'PIN_INVALID',
      );
    await pumpGate(tester, api);
    await tester.enterText(find.byKey(const Key('unlock-pin')), '135790');
    await tester.tap(find.text('Unlock'));
    await tester.pumpAndSettle();
    expect(find.text('Wrong PIN. 4 tries left.'), findsOne);
    expect(find.text('Enter your PIN'), findsOne);
  });

  testWidgets('first setup offers a PIN with Not now', (tester) async {
    final api = PinApi(verified(prompt: true));
    await pumpGate(tester, api);
    expect(find.text('Add a PIN?'), findsOne);
    await tester.enterText(find.byKey(const Key('new-pin')), '123456');
    await tester.enterText(find.byKey(const Key('confirm-pin')), '123456');
    await tester.tap(find.text('Save PIN'));
    await tester.pump();
    expect(find.text('Avoid digits in a row, like 123456.'), findsOne);
    await tester.enterText(find.byKey(const Key('new-pin')), '246810');
    await tester.enterText(find.byKey(const Key('confirm-pin')), '246811');
    await tester.tap(find.text('Save PIN'));
    await tester.pump();
    expect(find.text('The two PINs do not match.'), findsOne);
    expect(api.writes, isEmpty);

    await tester.tap(find.text('Not now'));
    await tester.pumpAndSettle();
    expect(api.writes.keys, ['/security/pin/skip']);
    expect(find.text('Add a PIN?'), findsNothing);
  });

  testWidgets('saving the first PIN unlocks the app', (tester) async {
    final api = PinApi(verified(prompt: true));
    final container = await pumpGate(tester, api);
    await tester.enterText(find.byKey(const Key('new-pin')), '246810');
    await tester.enterText(find.byKey(const Key('confirm-pin')), '246810');
    await tester.tap(find.text('Save PIN'));
    await tester.pumpAndSettle();
    expect(api.writes['/security/pin'], {'pin': '246810'});
    expect(container.read(unlockTokenProvider), 'token-1');
    expect(find.text('Add a PIN?'), findsNothing);
    expect(find.text('Enter your PIN'), findsNothing);
  });

  testWidgets('forgot PIN signs out after the server resets it', (
    tester,
  ) async {
    final api = PinApi(verified(set: true));
    final container = await pumpGate(tester, api);
    await tester.tap(find.text('Forgot PIN?'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Sign out and reset'));
    await tester.pumpAndSettle();
    expect(api.writes.keys, contains('/security/pin/forgot'));
    final auth = container.read(authenticationProvider.notifier) as FakeAuth;
    expect(auth.signOuts, 1);
  });

  test(
    'the unlock token is sent and a locked reply asks for the PIN',
    () async {
      String? sent;
      var asked = 0;
      final client = ApiClient(
        'https://example.test',
        () async => 'token',
        unlockToken: () => 'unlock-1',
        onPinRequired: () => asked++,
        client: MockClient((request) async {
          sent = request.headers['X-Budgee-Unlock'];
          return http.Response(
            '{"error":{"code":"PIN_REQUIRED","message":"Enter your PIN."}}',
            423,
          );
        }),
      );
      await expectLater(client.get('/me'), throwsA(isA<ApiFailure>()));
      expect(sent, 'unlock-1');
      expect(asked, 1);
      client.close();
    },
  );
}
