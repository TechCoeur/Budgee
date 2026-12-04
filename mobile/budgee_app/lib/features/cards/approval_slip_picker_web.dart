// Web/PWA only. Keep file bytes in memory until the authenticated card write.
// ignore_for_file: avoid_web_libraries_in_flutter, deprecated_member_use
import 'dart:convert';
import 'dart:html' as html;
import 'dart:typed_data';

Future<Map<String, dynamic>?> pickApprovalSlip() async {
  final input = html.FileUploadInputElement()..accept = 'image/jpeg,image/png';
  input.click();
  await input.onChange.first;
  final file = input.files?.firstOrNull;
  if (file == null) return null;
  if (file.size > 2000000) {
    throw const FormatException('Choose an image under 2 MB.');
  }
  if (file.type != 'image/jpeg' && file.type != 'image/png') {
    throw const FormatException('Choose a JPEG or PNG image.');
  }
  final reader = html.FileReader()..readAsArrayBuffer(file);
  await reader.onLoadEnd.first;
  if (reader.error != null || reader.result is! ByteBuffer) {
    throw const FormatException('Could not read this image.');
  }
  final bytes = (reader.result! as ByteBuffer).asUint8List();
  if (bytes.isEmpty) throw const FormatException('Choose a non-empty image.');
  return {
    'fileName': file.name.length > 100
        ? file.name.substring(0, 100)
        : file.name,
    'contentType': file.type,
    'data': base64Encode(bytes),
  };
}
