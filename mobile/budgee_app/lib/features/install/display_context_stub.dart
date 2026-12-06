import 'install_context.dart';

/// Native builds are already installed apps: no web install guidance.
InstallContext detectInstallContext() => InstallContext.installed;
