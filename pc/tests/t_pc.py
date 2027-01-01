# PingMen.exe 를 가짜 후크 입력과 127.0.0.1 의 가짜 중계 서버로 시험 (진짜 설정 · 진짜 알림은 건드리지 않음)
#   python -X utf8 t_pc.py <PingMen.exe> [시험 폴더]
import sys, os, json, subprocess, threading, http.server, tempfile, shutil, time, datetime, atexit
exe = os.path.abspath(sys.argv[1]); base = os.path.abspath(sys.argv[2]) if len(sys.argv) > 2 else tempfile.mkdtemp(prefix='pingmen-')
root = os.path.join(base, 't-%d' % os.getpid()); os.makedirs(root); atexit.register(lambda: shutil.rmtree(root, ignore_errors=True))
def unreg():
    import winreg
    try: winreg.DeleteKey(winreg.HKEY_CURRENT_USER, r'Software\NowTest\PingMen')   # '설치형' 시험이 만든 가짜 제거 항목
    except OSError: pass
atexit.register(unreg)
settings = os.path.join(root, 'claude-settings.json')
env = dict(os.environ, CLANOTINOW_HOME=root, CLANOTINOW_TESTROOT=root, CLANOTINOW_CLAUDE_SETTINGS=settings, NAMULABS_CMD_TEST='t%d' % os.getpid())
got = []; code = [200]; raw = []
class H(http.server.BaseHTTPRequestHandler):
    def do_POST(s):
        b = s.rfile.read(int(s.headers['Content-Length']))
        if code[0] == 200: raw.append(b.decode())
        s.send_response(code[0]); s.send_header('Content-Length', '2'); s.end_headers(); s.wfile.write(b'{}')
    def log_message(*a): pass
srv = http.server.ThreadingHTTPServer(('127.0.0.1', 0), H); threading.Thread(target=srv.serve_forever, daemon=True).start()
url = 'http://127.0.0.1:%d' % srv.server_port
def conf(server=url, lang='ko', **rules):
    c = {'Server': server, 'Topic': 'cnn_test', 'Key': 'A' * 43, 'Mode': 'installed', 'SetupDone': True, 'Lang': lang, 'PcName': 'TEST', 'Rules': dict({'MinSeconds': 0}, **rules)}
    json.dump(c, open(os.path.join(root, 'config.json'), 'w', encoding='utf-8'))
def run(*args, inp='', wait=30):
    p = subprocess.run([exe, *args], input=inp.encode(), capture_output=True, env=env, timeout=wait, creationflags=0x08000000)
    return p.returncode, p.stdout.decode('utf-8', 'replace').strip()
def sent():
    out = []
    while raw: out.append(json.loads(run('decode', raw.pop(0))[1]))
    return out
def wait_raw(n, s=12):
    e = time.time() + s
    while len(raw) < n and time.time() < e: time.sleep(.1)
def tr(name, *turns, title=None, tail=()):
    p = os.path.join(root, name + '.jsonl')
    with open(p, 'w', encoding='utf-8') as f:
        if title: f.write(json.dumps({'type': 'custom-title', 'customTitle': title}, ensure_ascii=False) + '\n')
        for ask, answer, tools in turns:
            f.write(json.dumps({'type': 'user', 'timestamp': '2027-01-02T00:00:00Z', 'cwd': 'C:/p/' + name, 'message': {'content': ask}}, ensure_ascii=False) + '\n')
            for t in tools: f.write(json.dumps({'type': 'assistant', 'timestamp': '2027-01-02T00:02:00Z', 'message': {'content': [dict(type='tool_use', **t)]}}) + '\n')
            f.write(json.dumps({'type': 'user', 'message': {'content': [{'type': 'tool_result', 'content': 'x' * 300000}]}}) + '\n')
            if answer: f.write(json.dumps({'type': 'assistant', 'timestamp': '2027-01-02T00:03:00Z', 'message': {'content': [{'type': 'text', 'text': answer}]}}, ensure_ascii=False) + '\n')
        for x in tail: f.write(json.dumps(x) + '\n')
    return p
def hook(ev, sid, path=None, **k): return run('hook', inp=json.dumps(dict(hook_event_name=ev, session_id=sid, transcript_path=path, **k)))
bad = []; n = 0
def ok(name, cond, info=''):
    global n; n += 1
    if not cond: bad.append(name)
    print(('ok   ' if cond else 'FAIL ') + name + ('' if cond else '  ' + str(info)[:600]))
def busy(): return sorted(os.listdir(os.path.join(root, 'state', 'busy')))
def clear():
    for d in ('busy', 'done', 'outbox'): shutil.rmtree(os.path.join(root, 'state', d), ignore_errors=True)
    raw.clear()
edit = {'name': 'Edit', 'input': {'file_path': 'C:/p/a.cs'}}; bash = {'name': 'Bash', 'input': {'command': 'x'}}

# ── 기본: 요약 · 걸린 일 · 이번 턴만
conf(AllDoneAlert=False)
a = tr('alpha', ('첫 번째 일', '옛 답', [bash, bash]), ('두 번째 일', '다 했습니다. **끝**', [edit, bash]), title='알파 세션')
hook('UserPromptSubmit', 'a', a); ok('일을 시작하면 표시만', busy() == ['a'] and not raw, (busy(), raw))
hook('Stop', 'a', a); m = sent()
ok('끝 알림 하나', len(m) == 1 and m[0]['kind'] == 'done' and m[0]['title'] == '✅ 작업 완료 · 알파 세션' and m[0]['body'] == '다 했습니다. 끝' and m[0]['files'] == ['a.cs'], m)
ok('이번 턴의 명령만 셈', m and '명령 1번' in m[0]['how'], m)
ok('하루 합계가 함께 감', m and m[0]['day']['n'] == 1 and m[0]['day']['files'] == 1 and m[0]['day']['top'][0]['p'] == 'alpha', m)
ok('지금 하는 일은 켜야만 감', m and 'live' not in m[0], m)
ok('기본 말투: 모두 끝남', (conf(), hook('Stop', 'a', a), sent())[2][0]['title'] == '모든 작업이 끝났습니다.')
conf(lang='en'); hook('Stop', 'a', a); m = sent()
ok('영어 알림', m[0]['title'] == 'All work is done.' and '1 file edited' in m[0]['how'] and '1 command run' in m[0]['how'], m)
# ── 두 세션: 마지막에 한 번 · 닫힌 세션 · 사람이 멈춘 세션 · 오류
conf(AllDoneAlert=False); clear(); b = tr('beta', ('일', '둘째 끝', []), title='베타')
hook('UserPromptSubmit', 'a', a); hook('UserPromptSubmit', 'b', b); hook('Stop', 'a', a); ok('다른 세션이 일하면 모아 둠', not raw)
hook('Stop', 'b', b); m = sent(); ok('마지막에 묶어서', len(m) == 1 and m[0]['kind'] == 'all' and '알파' in m[0]['body'] and '베타' in m[0]['body'], m)
hook('UserPromptSubmit', 'a', a); hook('UserPromptSubmit', 'b', b); hook('Stop', 'a', a); hook('SessionEnd', 'b', b); m = sent()
ok('기다리던 세션을 닫으면 모아 둔 것을 보냄', len(m) == 1 and '알파' in m[0]['title'], m)
hook('UserPromptSubmit', 'b', b); time.sleep(1.1)
open(b, 'a').write(json.dumps({'type': 'user', 'message': {'content': [{'type': 'text', 'text': '[Request interrupted by user]'}]}}) + '\n')
hook('Stop', 'a', a); m = sent(); ok('Esc 로 멈춘 세션은 기다리지 않음', len(m) == 1, (m, busy()))
hook('UserPromptSubmit', 'b', b); hook('Stop', 'a', a); ok('멈춘 뒤 다시 시킨 세션은 기다림', not raw and busy() == ['b'], busy()); clear()
hook('UserPromptSubmit', 'a', a); hook('UserPromptSubmit', 'b', b); hook('Stop', 'a', a)
hook('StopFailure', 'b', b, error='rate_limit', last_assistant_message='API Error: Rate limit reached'); m = sent()
ok('오류로 멈추면 바로 알리고 모아 둔 것도', [x['kind'] for x in m] == ['stop', 'done'] and '한도' in m[0]['body'] and 'Rate limit' in m[0]['how'], m)
conf(StopAlerts=False); hook('StopFailure', 'b', b, error='server_error'); ok('멈춤 알림 끄기', not raw)
# ── 질문 · 권한
conf(); hook('PreToolUse', 'a', a, tool_name='AskUserQuestion', tool_input={'questions': [{'question': '어느 쪽?', 'options': [{'label': '가'}, {'label': '나'}]}]}); m = sent()
ok('질문', m[0]['kind'] == 'ask' and m[0]['ask'] == '어느 쪽?' and m[0]['options'] == ['가', '나'], m)
hook('Notification', 'a', a, message='Claude needs your permission to use Bash', notification_type='permission_prompt'); m = sent(); ok('권한 확인', m[0]['kind'] == 'input' and m[0]['body'].startswith('Bash'), m)
hook('Notification', 'a', a, message='Claude is waiting', notification_type='idle_prompt'); ok('한가할 때 알림은 안 보냄', not raw)
hook('Stop', 'n', None, cwd='C:/p/none', last_assistant_message='후크가 준 답입니다.'); m = sent(); ok('기록 파일이 없어도 마지막 답으로', '후크가 준 답입니다.' in m[0]['body'], m)
# ── 프로젝트마다
conf(Projects=[{'Name': 'ALPHA', 'Mode': 'ask'}, {'Name': 'beta', 'Mode': 'off'}]); clear()
hook('UserPromptSubmit', 'a', a); ok('모두가 아닌 프로젝트는 세지 않음', busy() == []); hook('Stop', 'a', a); ok('질문만: 끝 알림 없음', not raw)
q = tr('alpha', ('일', '커밋할까요?', [])); hook('Stop', 'a', q); m = sent(); ok('질문만: 질문은 옴', len(m) == 1 and m[0]['kind'] == 'ask', m)
q = tr('beta', ('일', '할까요?', [])); hook('Stop', 'b', q); hook('Notification', 'b', q, message='needs your permission to use X', notification_type='permission_prompt'); ok('알리지 않음: 아무것도 안 옴', not raw)
# ── 지금 하는 일
a = tr('alpha', ('일', '끝', []), title='알파 세션'); conf(Live=True); clear()
t0 = time.time(); hook('UserPromptSubmit', 'a', a); took = time.time() - t0; wait_raw(1); m = sent()
ok('시작하면 조용한 소식', len(m) == 1 and m[0]['kind'] == 'sync' and m[0]['live'][0]['s'] == '알파 세션' and 'est' not in m[0]['live'][0], m)
hook('Stop', 'a', a); m = sent(); ok('끝 알림에 빈 목록', len(m) == 1 and m[0]['live'] == [] and m[0]['kind'] != 'sync', m)
for i in range(8): hook('Stop', 'a', a)
raw.clear(); conf(Live=True, LabEstimate=True); hook('UserPromptSubmit', 'a', a); wait_raw(1); m = sent(); ok('실험실: 여덟 번 해 본 뒤에야 짐작', m and m[0]['live'][0].get('est', 0) > 0, m)
open(os.path.join(root, 'state', 'live-count.txt'), 'w').write(datetime.datetime.now().strftime('%Y%m%d') + ' 100'); hook('UserPromptSubmit', 'z', a); time.sleep(2); ok('하루 몫을 넘으면 조용한 소식은 그침', not raw)
# ── 못 보낸 알림
conf(server='http://127.0.0.1:9'); clear(); t0 = time.time(); c, _ = hook('Stop', 'a', a); took = time.time() - t0
box = os.path.join(root, 'state', 'outbox'); ok('끊겨도 후크는 성공으로 끝나고 남겨 둠', c == 0 and len(os.listdir(box)) == 1 and took < 15, (c, took))
conf(); wait_raw(1, 20); m = sent(); ok('다시 이어지면 저절로 보냄', len(m) == 1, m); time.sleep(1); ok('보낸 뒤 비움', os.listdir(box) == [])
code[0] = 429; hook('Stop', 'a', a); ok('서버가 그만 받으면 남겨 둠', len(os.listdir(box)) == 1); code[0] = 200; wait_raw(1, 20); ok('풀리면 보냄', len(sent()) == 1)
code[0] = 400; hook('Stop', 'a', a); ok('다시 보내도 안 될 일은 남기지 않음', os.listdir(box) == []); code[0] = 200
os.makedirs(box, exist_ok=True); old = {'kind': 'done', 'title': '옛것', 'body': '', 'ts': int((time.time() - 90000) * 1000)}
json.dump(old, open(os.path.join(box, '1_x.json'), 'w')); open(os.path.join(box, '2_y.json'), 'w').write('{깨짐'); run('flush'); ok('하루 지난 것 · 깨진 것은 버림', os.listdir(box) == [] and not raw, os.listdir(box))
# ── 해로운 글 · 지나치게 긴 글
evil = tr('alpha', ('일', '앞\u202e뒤집힘\u2066\u200b \x07끝', []), title='제\u202e목' + '가나다라마바사아자차카타파하' * 300)
hook('Stop', 'a', evil); m = sent(); s = json.dumps(m, ensure_ascii=False)
ok('방향을 뒤집는 글자를 지움', m and not any(ch in s for ch in '\u202e\u2066\u200b') and '\\u0007' not in s and len(m[0]['title']) <= 160, s)
import random; R = random.Random(1); noise = lambda k: ''.join(chr(R.randrange(0xac00, 0xd7a3)) for _ in range(k))
big = {'questions': [{'question': noise(5000), 'options': [{'label': noise(900)} for _ in range(4)]}]}
hook('PreToolUse', 'a', tr('alpha', ('일', '끝', []), title=noise(3000)), tool_name='AskUserQuestion', tool_input=big); size = len(raw[0]) if raw else 0; m = sent(); ok('아주 긴 질문도 한 통(4096 바이트)에 들어감', 0 < size <= 4096 and m[0]['ask'], size)
many = tr('alpha', ('일', '끝. ' + noise(6000), [{'name': 'Edit', 'input': {'file_path': noise(60) + str(i)}} for i in range(40)]), title=noise(200)); hook('Stop', 'a', many); size = len(raw[0]) if raw else 0; ok('긴 결과도 한 통에', 0 < size <= 4096, size); raw.clear()
t0 = time.time(); hook('Stop', 'a', tr('alpha', ('일', '[' * 300000 + '](' * 100000, []))); ok('기호만 끝없는 글에도 멈추지 않음', time.time() - t0 < 8 and len(raw) == 1, time.time() - t0); raw.clear()
c, _ = run('hook', inp='[' * 200000); ok('깊이 겹친 JSON 에도 죽지 않음', c == 0, c); c, _ = run('hook', inp='not json'); ok('JSON 이 아니어도 0', c == 0)
p = tr('alpha', ('일', '끝', [])); open(p, 'a').write('[' * 100000 + '\n{"type":"assistant","isSidechain":"yes","message":"?"}\n{"type":"user","message":7}\n'); hook('Stop', 'a', p); ok('이상한 줄이 섞여도 알림이 감', len(sent()) == 1)
# ── 사용량
def status(f, w, r1=4000000000): return json.dumps({'rate_limits': {'five_hour': {'used_percentage': f, 'resets_at': r1}, 'seven_day': {'used_percentage': w, 'resets_at': 4000000000}}})
c, o = run('statusline', inp=status(20, 30)); m = sent(); ok('사용량 줄', o == '🔔 5시간 20% · 주간 30%' and m[0]['kind'] == 'sync', (o, m))
run('statusline', inp=status(85, 30)); m = sent(); ok('80% 경고 한 번', len(m) == 1 and m[0]['kind'] == 'usage' and '85%' in m[0]['title'], m); run('statusline', inp=status(86, 30)); ok('같은 단계는 다시 안 알림', not raw)
# ── 후크 설치 (시험용 settings.json) · 명령줄
json.dump({'model': 'x', 'hooks': {'Stop': [{'hooks': [{'type': 'command', 'command': 'other.exe'}]}]}}, open(settings, 'w')); conf()
c, o = run('status', '--json'); s = json.loads(o); ok('상태: 아직 연결 안 됨', s['hooks'] == 0 and s['version'].count('.') == 2 and s['waiting'] == 0, o)
c, o = run('mode', 'installed'); s = json.load(open(settings, encoding='utf-8'))
ok('후크 일곱 개 · 남의 것은 그대로', {'StopFailure', 'Interrupt', 'Stop'} <= set(s['hooks']) and s['hooks']['Stop'][0]['hooks'][0]['command'] == 'other.exe' and s['model'] == 'x', o)
ok('시험 폴더에만 설치', root.replace('\\', '/').lower() in s['hooks']['StopFailure'][0]['hooks'][0]['command'].replace('\\', '/').lower(), s['hooks']['StopFailure'])
c, o = run('today', '--json'); d = json.loads(o); ok('오늘 정리', c == 0 and d['turns'] > 5 and d['projects'][0]['seconds'] > 0, o)
c, o = run('today', '2020-01-01'); ok('일이 없던 날', c == 0 and '없습니다' in o, o); c, o = run('today', 'x'); ok('날짜가 아니면 2', c == 2)
t = os.path.join(root, 'turns.jsonl'); open(t, 'a').write('깨진 줄\n{"T":1}\n[[[[\n'); c, o = run('today', '--json'); ok('장부에 깨진 줄이 있어도', json.loads(o)['turns'] == d['turns'], o)
srv.shutdown(); print('%d/%d' % (n - len(bad), n)); sys.exit(1 if bad else 0)
