import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:qr/qr.dart';

/// The stable, approved PWA address (BG-50). Never a commit preview URL,
/// because previews expire and are not allowed by the API's CORS policy.
const stablePwaUrl = 'https://budgeeapp.techcoeur.com/';

/// Opens the "Install on your phone" guide.
Future<void> showInstallGuide(BuildContext context) =>
    showDialog<void>(context: context, builder: (_) => const InstallGuide());

/// Opens Home Screen steps for the phone browser Budgee is open in (BG-59).
Future<void> showHomeScreenGuide(BuildContext context) =>
    showDialog<void>(context: context, builder: (_) => const HomeScreenGuide());

class HomeScreenGuide extends StatelessWidget {
  const HomeScreenGuide({super.key});

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    return AlertDialog(
      title: const Text('Add Budgee to your Home Screen'),
      content: SingleChildScrollView(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 380),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              const Text(
                'Open Budgee from your Home Screen like an app, full screen '
                'and one tap away.',
              ),
              const SizedBox(height: 12),
              Text('iPhone or iPad (Safari)', style: text.titleSmall),
              const Text('Tap Share, then Add to Home Screen.'),
              const SizedBox(height: 8),
              Text('Android (Chrome)', style: text.titleSmall),
              const Text(
                'Tap the three-dot menu at the top right, then Install app or Add to Home screen.',
              ),
              const SizedBox(height: 12),
              Text(
                'This adds the Budgee web app. It is not an App Store or '
                'Google Play app.',
                style: text.bodySmall,
              ),
            ],
          ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('Close'),
        ),
      ],
    );
  }
}

class InstallGuide extends StatelessWidget {
  const InstallGuide({super.key});

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    return AlertDialog(
      title: const Text('Use Budgee on your phone'),
      content: SingleChildScrollView(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 380),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              const Text(
                'Scan with your phone camera to open Budgee in the browser, '
                'then add it to your Home Screen.',
              ),
              const SizedBox(height: 16),
              const Center(
                child: FittedBox(
                  fit: BoxFit.scaleDown,
                  child: QrCodeView(data: stablePwaUrl, size: 200),
                ),
              ),
              const SizedBox(height: 12),
              Row(
                children: [
                  Expanded(
                    child: SelectableText(stablePwaUrl, style: text.bodyMedium),
                  ),
                  IconButton(
                    tooltip: 'Copy link',
                    icon: const Icon(Icons.copy_outlined),
                    onPressed: () async {
                      await Clipboard.setData(
                        const ClipboardData(text: stablePwaUrl),
                      );
                      if (context.mounted) {
                        ScaffoldMessenger.maybeOf(context)?.showSnackBar(
                          const SnackBar(content: Text('Link copied')),
                        );
                      }
                    },
                  ),
                ],
              ),
              const SizedBox(height: 12),
              Text('iPhone (Safari)', style: text.titleSmall),
              const Text('Tap Share, then Add to Home Screen.'),
              const SizedBox(height: 8),
              Text('Android (Chrome)', style: text.titleSmall),
              const Text(
                'Tap the three-dot menu at the top right, then Install app or Add to Home screen.',
              ),
              const SizedBox(height: 12),
              Text(
                'This adds the Budgee web app. It is not an App Store or '
                'Google Play app.',
                style: text.bodySmall,
              ),
            ],
          ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('Close'),
        ),
      ],
    );
  }
}

/// A QR code drawn from [data], with a screen-reader label naming the link.
class QrCodeView extends StatelessWidget {
  const QrCodeView({required this.data, this.size = 200, super.key});
  final String data;
  final double size;

  @override
  Widget build(BuildContext context) => Semantics(
    image: true,
    label: 'QR code for $data',
    child: Container(
      color: Colors.white,
      // The quiet zone keeps phone cameras reading reliably in dark mode.
      padding: const EdgeInsets.all(12),
      child: CustomPaint(
        size: Size.square(size),
        painter: _QrPainter(
          QrImage(
            QrCode(
              payload: QrPayload.fromString(data),
              errorCorrectLevel: QrErrorCorrectLevel.medium,
            ),
          ),
        ),
      ),
    ),
  );
}

class _QrPainter extends CustomPainter {
  _QrPainter(this.image);
  final QrImage image;

  @override
  void paint(Canvas canvas, Size size) {
    final count = image.moduleCount;
    final cell = size.width / count;
    final paint = Paint()..color = Colors.black;
    for (var row = 0; row < count; row++) {
      for (var column = 0; column < count; column++) {
        if (image.isDark(row, column)) {
          canvas.drawRect(
            Rect.fromLTWH(column * cell, row * cell, cell + 0.5, cell + 0.5),
            paint,
          );
        }
      }
    }
  }

  @override
  bool shouldRepaint(_QrPainter old) => false;
}
