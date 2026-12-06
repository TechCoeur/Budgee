// Clears one-time auth values from the address bar on web; no-op elsewhere.
export 'browser_location_stub.dart'
    if (dart.library.html) 'browser_location_web.dart';
