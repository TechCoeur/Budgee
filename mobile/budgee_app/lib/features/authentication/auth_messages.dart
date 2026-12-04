import 'package:supabase_flutter/supabase_flutter.dart';

import '../../core/api_client.dart';

enum AuthAction { signIn, register, updatePassword }

/// Shown before submit wherever a new password is chosen (BG-48).
const passwordPolicy =
    'At least 12 characters. Avoid passwords used elsewhere.';

const _network =
    'Could not reach the sign-in service. Check your connection and try again.';
const _unavailable =
    'The sign-in service is having trouble. Try again in a few minutes.';
const _rateLimited =
    'Too many attempts. Wait a few minutes before trying again.';
const _expiredRecovery =
    'Your recovery link has expired or was already used. Go back to sign in and request a new link.';
const _weak =
    'Choose a stronger password: at least 12 characters, not one that has appeared in a data breach.';

/// Maps provider failures to safe, actionable guidance (BG-48).
///
/// Only stable error codes are inspected. Provider messages, tokens and
/// emails are never echoed. Sign-in keeps one message for "wrong email" and
/// "wrong password", and reset requests are not mapped at all, so neither
/// form reveals whether an address is registered.
String authFailureMessage(Object error, AuthAction action) {
  if (error is ApiFailure) return error.message;
  if (error is AuthRetryableFetchException) {
    return error.statusCode == null ? _network : _unavailable;
  }
  if (error is AuthWeakPasswordException) {
    return error.reasons.contains('pwned')
        ? 'This password has appeared in a known data breach. Choose a different one.'
        : _weak;
  }
  if (error is AuthException) {
    final status = int.tryParse(error.statusCode ?? '');
    switch (error.code) {
      case 'invalid_credentials':
        return 'Email or password is incorrect.';
      case 'email_not_confirmed':
        return 'Confirm your email first: open the link we sent you, then sign in. Check Spam or All Mail if you cannot find it.';
      case 'over_request_rate_limit':
      case 'over_email_send_rate_limit':
        return _rateLimited;
      case 'weak_password':
        return _weak;
      case 'same_password':
        return 'Choose a password different from your current one.';
      case 'session_not_found':
      case 'session_expired':
      case 'refresh_token_not_found':
      case 'refresh_token_already_used':
      case 'flow_state_expired':
      case 'flow_state_not_found':
      case 'otp_expired':
      case 'bad_jwt':
        return action == AuthAction.updatePassword
            ? _expiredRecovery
            : 'Your session has ended. Please sign in again.';
      case 'reauthentication_needed':
        return _expiredRecovery;
      case 'signup_disabled':
        return 'New accounts are not open right now.';
      case 'email_address_invalid':
      case 'validation_failed':
        return 'Check that your email address is typed correctly.';
      case 'user_already_exists':
      case 'email_exists':
        return 'Could not create this account. If you already have one, sign in or reset your password.';
    }
    if (status == 429) return _rateLimited;
    if (status != null && status >= 500) return _unavailable;
    if (action == AuthAction.signIn && status == 400) {
      return 'Email or password is incorrect, or your email is not confirmed yet.';
    }
    if (action == AuthAction.updatePassword && status == 401) {
      return _expiredRecovery;
    }
    if (action == AuthAction.updatePassword && status == 422) {
      return 'That password was not accepted. Use at least 12 characters and one you have not used here before.';
    }
  }
  return switch (action) {
    AuthAction.signIn =>
      'Could not sign in. Check your details and connection, then try again.',
    AuthAction.register => 'Could not create your account. Check your details and connection, then try again.',
    AuthAction.updatePassword => 'Could not update your password. Check your connection or request a new recovery link.',
  };
}
