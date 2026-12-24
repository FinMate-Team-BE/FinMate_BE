import 'dart:convert';
import 'dart:io';
import 'package:crypto/crypto.dart';
import 'package:dio/dio.dart';
import 'package:drift/drift.dart' show Value;
import 'package:drift/native.dart';
import 'package:finmate/core/database/app_database.dart';
import 'package:finmate/core/database/sync_service.dart';
import 'package:finmate/features/transactions/data/local_transaction_mapper.dart';
import 'package:finmate/features/transactions/domain/entities/transaction_entity.dart';
import 'package:flutter_test/flutter_test.dart';
import '../../../../../FinMate_FE_Mobile/test/fixtures/fixture.dart';

/// Unit report Function531: one flutter test per selected fixture. Each builds an in-memory queue of [queued] transactions
/// (req-1, req-2, ... in FIFO order, the first starting at [startRetry] attempts), answers the original SyncService.processQueue
/// with the scripted [responses] and reports the synced count, calls, what is left in the queue and each transaction's sync status.
void main() {
  final bytes = File(Platform.environment['REPORT_CATALOG']!).readAsBytesSync();
  final fixtureHash = sha256.convert(bytes).toString();
  final document = jsonDecode(utf8.decode(bytes)) as Map<String, dynamic>;
  final selected = (jsonDecode(File(Platform.environment['REPORT_SELECTED']!).readAsStringSync()) as List).cast<String>().toSet();
  for (final data in (document['cases'] as List).cast<Map<String, dynamic>>()) {
    if (!selected.contains(data['id']) || data['functionId'] != 'Function531') continue;
    test(data['testName'] as String, () async {
      print('REPORT_CASE ${jsonEncode({'caseId': data['id'], 'fixtureSha256': fixtureHash})}');
      final input = data['input'] as Map<String, dynamic>;
      final expected = data['expected'] as Map<String, dynamic>;
      final db = AppDatabase.forTesting(NativeDatabase.memory());
      addTearDown(db.close);
      final queued = input['queued'] as int;
      for (var i = 1; i <= queued; i++) {
        final pending = TransactionEntity(
          id: 'local-req-$i', amountCents: BigInt.from(45000 * i), type: TransactionType.expense, description: 'Cơm trưa $i',
          date: DateTime.utc(2026, 9, 30), accountId: 'acc-1', isSynced: false, clientRequestId: 'req-$i');
        await db.insertLocalTransaction(toCompanion(pending));
        await db.enqueueSync(SyncQueueCompanion.insert(
          clientRequestId: 'req-$i', endpoint: '/api/v1/transactions', payload: jsonEncode(pending.toRequestJson()),
          createdAt: DateTime.utc(2026, 9, 30, 8, 0, i), retryCount: Value(i == 1 ? input['startRetry'] as int : 0)));
      }
      final script = (input['responses'] as String).split(',').where((s) => s.isNotEmpty).toList();
      final serverRow = Map<String, dynamic>.from((fixtureData('transactions') as List)[2] as Map);
      var call = 0;
      final adapter = RouteAdapter((o) {
        final step = call < script.length ? script[call] : 'ok';
        call++;
        final request = (o.data as Map)['clientRequestId'];
        switch (step) {
          case 'net': throwNetworkDown(o);
          case 'timeout': throw DioException(requestOptions: o, type: DioExceptionType.receiveTimeout);
          case 'okNull': return respondJson({'success': true, 'data': null});
          case 'ok': return respondJson({'success': true, 'data': {...serverRow, 'id': 'srv-$request', 'clientRequestId': request}});
          default: return respondJson({'success': false, 'data': null, 'error': {'code': 'BAD', 'message': 'Từ chối'}}, status: int.parse(step));
        }
      });
      final synced = await SyncService(db: db, apiClient: testApiClient(adapter)).processQueue();

      final rows = await db.getAllTransactions();
      final statuses = [
        for (var i = 1; i <= queued; i++)
          rows.where((r) => r.id == 'srv-req-$i').isNotEmpty
              ? 'synced'
              : rows.where((r) => r.clientRequestId == 'req-$i').map((r) => r.syncStatus).firstOrNull ?? 'none'
      ].join('|');
      final left = await db.getPendingSyncItems();
      final actual = {
        'synced': synced,
        'calls': adapter.requests.length,
        'queue': left.map((q) => q.clientRequestId).join('|'),
        'retries': left.map((q) => q.retryCount).join('|'),
        'statuses': statuses,
      };
      for (final key in actual.keys) {
        expect(actual[key], expected[key], reason: key);
      }
    });
  }
}
