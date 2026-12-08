import 'dart:convert';
import 'dart:io';
import 'package:crypto/crypto.dart';
import '../../../../../FinMate_FE_Mobile/lib/features/qr_transfers/domain/vietqr_payload.dart';

/// Each selected fixture invokes the original mobile parser and checks every field.
/// A thrown check produces a failed native result and a nonzero process exit code.
void main(List<String> args) {
  final fixtureFile = File(args[0]);
  final bytes = fixtureFile.readAsBytesSync();
  final fixtureHash = sha256.convert(bytes).toString();
  final document = jsonDecode(utf8.decode(bytes)) as Map<String, dynamic>;
  final selected = (jsonDecode(File(args[1]).readAsStringSync()) as List).cast<String>().toSet();
  var failures = 0;
  for (final data in (document['cases'] as List).cast<Map<String, dynamic>>()) {
    if (!selected.contains(data['id']) || data['functionId'] != 'Function146') continue;
    var outcome = 'Passed';
    var error = '';
    try {
      final got = parseVietQrPayload(data['input']['raw'] as String);
      final actual = <String, dynamic>{'bankBin': got.bankBin, 'accountNumber': got.accountNumber,
        'amountCents': got.amountCents?.toString(), 'message': got.message, 'beneficiaryName': got.beneficiaryName};
      final expected = data['expected']['values'] as Map<String, dynamic>;
      for (final entry in expected.entries) {
        if (actual[entry.key] != entry.value) {
          throw StateError('${entry.key}: expected ${entry.value}, actual ${actual[entry.key]}');
        }
      }
    } catch (e, stack) {
      outcome = 'Failed'; error = '$e\n$stack'; failures++;
    }
    final trace = 'REPORT_CASE ${jsonEncode({'caseId': data['id'], 'fixtureSha256': fixtureHash})}';
    stdout.writeln(jsonEncode({'Name': data['testName'], 'Outcome': outcome,
      'EndTime': DateTime.now().toUtc().toIso8601String(), 'Output': trace, 'Error': error}));
  }
  exitCode = failures == 0 ? 0 : 1;
}
