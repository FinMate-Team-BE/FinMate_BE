import 'dart:convert';
import 'dart:io';
import 'package:crypto/crypto.dart';
import 'package:dio/dio.dart';
import 'package:finmate/core/native/notification_bridge.dart';
import 'package:finmate/core/network/auth_interceptor.dart';
import 'package:finmate/core/network/native_token_storage.dart';
import 'package:finmate/core/network/token_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import '../../../../../FinMate_FE_Mobile/test/fixtures/fixture.dart';

/// Token storage that also answers the native refresh channel with a scripted result.
class _NativeStorage extends InMemoryTokenStorage implements NativeRefresher {
  _NativeStorage(this.script);
  final String script;
  String? stale;

  @override
  Future<NativeRefreshResult> refreshViaNative({String? staleAccessToken}) async {
    stale = staleAccessToken;
    switch (script) {
      case 'ok': return const NativeRefreshResult(NativeRefreshStatus.ok, 'a-native');
      case 'okEmpty': return const NativeRefreshResult(NativeRefreshStatus.ok, '');
      case 'expired': return const NativeRefreshResult(NativeRefreshStatus.expired);
      case 'network': return const NativeRefreshResult(NativeRefreshStatus.network);
      default: throw StateError('native channel failed');
    }
  }
}

/// Unit report Function533: one flutter test per selected fixture. A Dio client carrying the original AuthInterceptor sends one GET;
/// a fake adapter answers the first call with [firstStatus], /auth/refresh with [refresh] and the retried call with [retry].
void main() {
  final bytes = File(Platform.environment['REPORT_CATALOG']!).readAsBytesSync();
  final fixtureHash = sha256.convert(bytes).toString();
  final document = jsonDecode(utf8.decode(bytes)) as Map<String, dynamic>;
  final selected = (jsonDecode(File(Platform.environment['REPORT_SELECTED']!).readAsStringSync()) as List).cast<String>().toSet();
  for (final data in (document['cases'] as List).cast<Map<String, dynamic>>()) {
    if (!selected.contains(data['id']) || data['functionId'] != 'Function533') continue;
    test(data['testName'] as String, () async {
      print('REPORT_CASE ${jsonEncode({'caseId': data['id'], 'fixtureSha256': fixtureHash})}');
      final input = data['input'] as Map<String, dynamic>;
      final expected = data['expected'] as Map<String, dynamic>;
      final path = input['path'] as String;
      final storage = input['storage'] == 'native' ? _NativeStorage(input['native'] as String) : InMemoryTokenStorage();
      await storage.saveTokens(accessToken: 'a-old', refreshToken: input['refreshToken'] as String);

      ResponseBody answer(String step, RequestOptions o) {
        if (step == 'net') throwNetworkDown(o);
        if (step == '200') return respondJson({'success': true, 'data': {'ok': true}});
        if (step == 'refresh200') return respondJson({'success': true, 'data': {'accessToken': 'a-new', 'refreshToken': 'r-new'}});
        if (step == 'refreshBad') return respondJson({'success': true, 'data': null});
        return respondJson({'success': false, 'data': null, 'error': {'code': 'X', 'message': 'x'}}, status: int.parse(step));
      }

      var mainCalls = 0;
      final adapter = RouteAdapter((o) {
        if (o.path.contains('/auth/refresh')) return answer(input['refresh'] as String, o);
        mainCalls++;
        return answer(mainCalls == 1 ? input['firstStatus'] as String : input['retry'] as String, o);
      });
      final dio = Dio(BaseOptions(baseUrl: 'http://test'))..httpClientAdapter = adapter;
      var expired = false;
      dio.interceptors.add(AuthInterceptor(dio: dio, tokenStorage: storage, onSessionExpired: () => expired = true));

      String result;
      try {
        final response = await dio.get<dynamic>(path);
        result = 'resolved:${response.statusCode}';
      } on DioException catch (e) {
        result = 'error:${e.response?.statusCode ?? e.type.name}';
      }
      final mains = adapter.requests.where((r) => !r.path.contains('/auth/refresh')).toList();
      final actual = {
        'result': result,
        'sessionExpired': expired ? 'yes' : 'no',
        'storedAccessToken': await storage.getAccessToken() ?? 'none',
        'calls': adapter.requests.map((r) => '${r.method} ${r.path}').join('|'),
        'retryAuth': mains.length > 1 ? mains.last.headers['Authorization'] as String : 'none',
        'staleSent': storage is _NativeStorage ? storage.stale ?? 'none' : 'none',
      };
      for (final key in actual.keys) {
        expect(actual[key], expected[key], reason: key);
      }
    });
  }
}
