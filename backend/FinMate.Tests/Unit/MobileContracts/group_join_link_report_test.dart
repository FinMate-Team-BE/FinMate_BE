import 'dart:convert';
import 'dart:io';
import 'package:crypto/crypto.dart';
import '../../../../../FinMate_FE_Mobile/lib/features/groups/domain/join_link.dart';

/// Unit report Function534: each selected fixture calls the original mobile parseGroupJoinLink and compares the join code.
/// A failed check produces a failed native result and a nonzero process exit code.
void main(List<String> args) {
  final bytes = File(args[0]).readAsBytesSync();
  final fixtureHash = sha256.convert(bytes).toString();
  final document = jsonDecode(utf8.decode(bytes)) as Map<String, dynamic>;
  final selected = (jsonDecode(File(args[1]).readAsStringSync()) as List).cast<String>().toSet();
  var failures = 0;
  for (final data in (document['cases'] as List).cast<Map<String, dynamic>>()) {
    if (!selected.contains(data['id']) || data['functionId'] != 'Function534') continue;
    var outcome = 'Passed';
    var error = '';
    try {
      final actual = parseGroupJoinLink(data['input']['raw'] as String);
      final expected = data['expected']['code'] as String?;
      if (actual != expected) {
        throw StateError('code: expected $expected, actual $actual');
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
