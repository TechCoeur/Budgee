// Where the web app is running, for contextual install guidance (BG-59).
export 'display_context_stub.dart'
    if (dart.library.html) 'display_context_web.dart';
