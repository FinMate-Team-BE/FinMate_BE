import 'dart:convert';
import 'dart:io';
import 'package:crypto/crypto.dart';
import 'package:finmate/core/format/money.dart';
import 'package:flutter_test/flutter_test.dart';

/// Unit report Function532: one flutter test per selected fixture; each calls the original mobile parseAmountInput.
void main() {
  final bytes = File(Platform.environment['REPORT_CATALOG']!).readAsBytesSync();
  final fixtureHash = sha256.convert(bytes).toString();
  final document = jsonDecode(utf8.decode(bytes)) as Map<String, dynamic>;
  final selected = (jsonDecode(File(Platform.environment['REPORT_SELECTED']!).readAsStringSync()) as List).cast<String>().toSet();
  for (final data in (document['cases'] as List).cast<Map<String, dynamic>>()) {
    if (!selected.contains(data['id']) || data['functionId'] != 'Function532') continue;
    test(data['testName'] as String, () {
      print('REPORT_CASE ${jsonEncode({'caseId': data['id'], 'fixtureSha256': fixtureHash})}');
      final input = data['input'] as Map<String, dynamic>;
      final actual = parseAmountInput(input['text'] as String, allowZero: input['allowZero'] as bool);
      expect(actual?.toString(), data['expected']['amount'] as String?);
    });
  }
}
