import 'package:flutter/material.dart';

/// A password input that starts obscured and offers an accessible show/hide
/// toggle (BG-51). Visibility is widget state only, so the value is obscured
/// again whenever the form is rebuilt from scratch, and it is never logged.
class PasswordField extends StatefulWidget {
  const PasswordField({
    required this.controller,
    required this.label,
    this.enabled = true,
    this.autofillHints,
    this.validator,
    this.helperText,
    this.textInputAction,
    this.onFieldSubmitted,
    super.key,
  });
  final TextEditingController controller;
  final String label;
  final bool enabled;
  final Iterable<String>? autofillHints;
  final FormFieldValidator<String>? validator;
  final String? helperText;
  final TextInputAction? textInputAction;
  final ValueChanged<String>? onFieldSubmitted;

  @override
  State<PasswordField> createState() => _PasswordFieldState();
}

class _PasswordFieldState extends State<PasswordField> {
  bool _visible = false;

  @override
  Widget build(BuildContext context) {
    final action = _visible ? 'Hide' : 'Show';
    return TextFormField(
      controller: widget.controller,
      enabled: widget.enabled,
      obscureText: !_visible,
      autocorrect: false,
      enableSuggestions: false,
      autofillHints: widget.autofillHints,
      validator: widget.validator,
      textInputAction: widget.textInputAction,
      onFieldSubmitted: widget.onFieldSubmitted,
      decoration: InputDecoration(
        labelText: widget.label,
        helperText: widget.helperText,
        helperMaxLines: 2,
        suffixIcon: IconButton(
          // An IconButton never submits the form, and a tap does not move
          // focus away from the field; keyboard users can still tab to it.
          tooltip: '$action ${widget.label.toLowerCase()}',
          isSelected: _visible,
          icon: Icon(
            _visible
                ? Icons.visibility_off_outlined
                : Icons.visibility_outlined,
            semanticLabel: '$action ${widget.label.toLowerCase()}',
          ),
          onPressed: widget.enabled
              ? () => setState(() => _visible = !_visible)
              : null,
        ),
      ),
    );
  }
}
