"""Gera dist/AlvisHome.apk com o JDK 21 e o Android SDK 35, sem Gradle.

--teste <pasta>  gera o APK de conferência, que fala só com o serviço falso deste computador.
"""
from pathlib import Path
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
SDK = Path(os.environ.get('ANDROID_HOME', Path.home() / 'AppData/Local/OpusAgent-Android'))
JDK = Path(os.environ.get('JAVA_HOME', r'C:\Program Files\Eclipse Adoptium\jdk-21.0.13.9-hotspot')) / 'bin'
TOOLS = next(p for p in (SDK / 'build-tools/35.0.0', SDK / 'android-15') if p.exists())
PLATFORM = next(p for p in (SDK / 'platforms/android-35/android.jar', SDK / 'android-35/android.jar') if p.exists())
# A mesma chave do Alvis Android: trocar de chave impediria atualizar o app instalado.
KEYS = Path.home() / '.opus-android-signing'
SOCKET = KEYS / 'nv-2.14.jar'
if hashlib.sha256(SOCKET.read_bytes()).hexdigest() != 'eed0fb6f5ef5db17d087039f1e829cfe827363b2863265258a96f0ed323313b7':
    sys.exit('O cliente de WebSocket não é o esperado.')

# Só do Android. O resto vem de app/Icons.cs, o mesmo desenho do Windows.
OWN = {
    'mouse': 'M12,3 A5.75,5.75 0 0 1 17.75,8.75 L17.75,15.25 A5.75,5.75 0 0 1 6.25,15.25 L6.25,8.75 A5.75,5.75 0 0 1 12,3 Z M12,7 L12,10',
    'blank': 'M12,12 L12,12',
}


def run(*args):
    subprocess.run([str(a) for a in args], check=True)


def vector(path, filled=False, hidden=False):
    line = '#00000000' if hidden else '#ffffffff'
    return f'''<vector xmlns:android="http://schemas.android.com/apk/res/android" android:width="24dp" android:height="24dp" android:viewportWidth="24" android:viewportHeight="24">
    <path android:fillColor="{'#ffffffff' if filled else '#00000000'}" android:strokeWidth="1.5" android:strokeColor="{line}" android:strokeLineJoin="round" android:strokeLineCap="round" android:pathData="{path}"/>
</vector>'''


def resources(tmp, test):
    res, assets = tmp / 'res', tmp / 'assets'
    shutil.copytree(HERE / 'res', res)
    icons = dict(re.findall(r'\["([a-z-]+)"\]="([^"]+)"', (ROOT / 'app/Icons.cs').read_text(encoding='utf8'))) | OWN
    used = set(re.findall(r'"([a-z]+(?:[-_][a-z]+)*)"', ''.join(p.read_text(encoding='utf8') for p in (HERE / 'app').glob('*.java'))))
    for name in used & icons.keys():
        (res / f'drawable/ic_{name.replace("-", "_")}.xml').write_text(vector(icons[name], hidden=name == 'blank'), encoding='utf8')
    (res / 'drawable/ic_star_on.xml').write_text(vector(icons['star'], filled=True), encoding='utf8')
    shutil.copytree(ROOT / 'app/Fonts', assets / 'fonts')
    apache = (HERE / 'Apache-2.0.txt').read_text(encoding='utf8')
    (assets / 'Licencas.txt').write_text('Inter: SIL Open Font License 1.1\n\n' + (ROOT / 'app/Fonts/Inter-OFL.txt').read_text(encoding='utf8')
        + '\n\nnv-websocket-client 2.14, de Takahiko Kawasaki: Apache License 2.0\n\n' + apache, encoding='utf8')
    if test:
        config = {'url': 'http://127.0.0.1:47000', 'key': 'sb_publishable_teste_local'}
    else:
        config = json.loads((ROOT / 'core/conta.json').read_text(encoding='utf8'))
        if not config['key'].startswith('sb_publishable_') or not config['url'].startswith('https://'):
            sys.exit('Falta o endereço público do serviço de contas.')
    (assets / 'account.json').write_text(json.dumps({k: config[k] for k in ('url', 'key')}))
    manifest = (HERE / 'AndroidManifest.xml').read_text(encoding='utf8')
    if test:
        manifest = manifest.replace('usesCleartextTraffic="false"', 'usesCleartextTraffic="true"').replace('android:name=".Main"', 'android:name=".Tour"').replace('.App"', '.Trial"').replace('    </application>',
            '<provider android:name=".Tour$Files" android:authorities="app.alvis.home.teste" android:exported="false"/><activity android:name=".Tour$Watch" android:theme="@style/Tela" android:configChanges="orientation|screenSize|keyboard|keyboardHidden"/></application>')
    (tmp / 'AndroidManifest.xml').write_text(manifest, encoding='utf8')
    run(TOOLS / 'aapt2.exe', 'compile', '--dir', res, '-o', tmp / 'resources.zip')
    run(TOOLS / 'aapt2.exe', 'link', '-o', tmp / 'base.apk', '-I', PLATFORM, '--manifest', tmp / 'AndroidManifest.xml', '-A', assets, tmp / 'resources.zip')


def build(tmp, output, test):
    resources(tmp, test)
    classes = tmp / 'classes'
    classes.mkdir()
    sources = [*(HERE / 'core').glob('*.java'), *(HERE / 'app').glob('*.java'), *((HERE / 'test/app').glob('*.java') if test else ())]
    run(JDK / 'javac.exe', '--release', '11', '-encoding', 'UTF-8', '-nowarn', '-Xlint:-options', '-classpath', os.pathsep.join(map(str, (PLATFORM, SOCKET))), '-d', classes, *sources)
    run(JDK / 'jar.exe', 'cf', tmp / 'code.jar', '-C', classes, '.')
    run(JDK / 'java.exe', '-cp', TOOLS / 'lib/d8.jar', 'com.android.tools.r8.D8', '--release', '--min-api', '26', '--lib', PLATFORM, '--output', tmp, tmp / 'code.jar', SOCKET)
    # Os dois cabeçalhos do ZIP são refeitos juntos antes do alinhamento: o aapt2 e o Python escrevem de jeitos diferentes.
    with zipfile.ZipFile(tmp / 'base.apk') as base, zipfile.ZipFile(tmp / 'code.apk', 'w') as apk:
        for item in base.infolist():
            apk.writestr(item.filename, base.read(item), compress_type=item.compress_type)
        apk.write(tmp / 'classes.dex', 'classes.dex', compress_type=zipfile.ZIP_DEFLATED)
    run(TOOLS / 'zipalign.exe', '-f', '4', tmp / 'code.apk', tmp / 'aligned.apk')
    signer = (JDK / 'java.exe', '-jar', TOOLS / 'lib/apksigner.jar')
    run(*signer, 'sign', '--ks', KEYS / 'local.p12', '--ks-pass', f'file:{KEYS / "password"}', '--out', tmp / 'signed.apk', tmp / 'aligned.apk')
    run(*signer, 'verify', tmp / 'signed.apk')
    run(TOOLS / 'zipalign.exe', '-c', '4', tmp / 'signed.apk')
    output.parent.mkdir(exist_ok=True)
    shutil.copyfile(tmp / 'signed.apk', output)
    print(output, round(output.stat().st_size / 1e6, 2), 'MB')


if __name__ == '__main__':
    test = sys.argv[1:2] == ['--teste']
    with tempfile.TemporaryDirectory() as folder:
        build(Path(folder), Path(sys.argv[2]) / 'AlvisHome-teste.apk' if test else ROOT / 'dist/AlvisHome.apk', test)
