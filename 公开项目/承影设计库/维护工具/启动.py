"""保持一个本地服务；关闭此窗口时不影响同端口的其他程序。"""
from pathlib import Path
import argparse, json, os, subprocess, time, sys, http.client, webbrowser
BASE=Path(__file__).resolve().parent.parent
os.chdir(BASE)
parser=argparse.ArgumentParser()
parser.add_argument('--web',action='store_true',help='手动启动网页版并打开浏览器')
parser.add_argument('--no-browser',action='store_true',help='仅运行本地网页服务')
parser.add_argument('--port',type=int,help='指定网页版端口')
args=parser.parse_args()
if not args.web and not args.no_browser and args.port is None:
    subprocess.Popen([str(BASE/'承影设计库.exe')])
    sys.exit(0)
if args.port is None:args.port=18765
if not 1024<=args.port<=65535: parser.error('端口须为 1024 到 65535')
endpoint=f'http://127.0.0.1:{args.port}/'
sync=[sys.executable,'-I','-B','-X','utf8',str(BASE/'维护工具/同步.py')]
def ready():
    c=http.client.HTTPConnection('127.0.0.1',args.port,timeout=.45)
    try:
        c.request('GET','/api/stats')
        res=c.getresponse()
        if res.status!=200:return False
        data=json.loads(res.read(1024*1024))
        return data['snapshot']==(BASE/'素材索引/当前.txt').read_text().strip() and data['total']>0
    except (OSError,KeyError,ValueError,http.client.HTTPException):
        return False
    finally:c.close()
def show():
    print('浏览入口',endpoint,flush=True)
    if not args.no_browser:webbrowser.open(endpoint)
if (BASE/'素材索引/同步事务.json').exists():
    subprocess.run(sync+['--recover'],check=True)
if ready():
    show()
    print('已复用现有设计库服务。')
    sys.exit(0)
if not (BASE/'前端界面/dist/index.html').is_file():sys.exit('前端尚未构建。')
proc=subprocess.Popen([str(BASE/'设计库.exe'),'serve',str(args.port)])
try:
    for n in range(120):
        if proc.poll() is not None:sys.exit('请检查本地端口和当前快照。')
        if ready():break
        time.sleep(.04)
    else:sys.exit('本地服务未响应。')
    show()
    print('保留此窗口即可浏览。按 Ctrl+C 或关闭窗口结束服务。',flush=True)
    while proc.poll() is None:
        subprocess.run(sync+['--due'])
        try:proc.wait(timeout=3600)
        except subprocess.TimeoutExpired:pass
except KeyboardInterrupt:
    pass
finally:
    if proc.poll() is None:proc.terminate()
