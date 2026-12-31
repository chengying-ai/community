"""运行 python -B 维护工具/净化测试.py。只做字符串审查，不加载第三方脚本。"""

import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "素材适配器"))
from 净化 import clean


class PreviewTest(unittest.TestCase):
    def test_static_svg(self):
        result = clean(dict(svg="""<svg viewBox="0 0 24 24" onload="void 0">
            <defs><linearGradient id="shine"><stop offset="1" stop-color="#aaa"/></linearGradient></defs>
            <path fill="url(#shine)" stroke="currentColor" d="M1 2L9 9"/>
        </svg>"""))
        self.assertEqual(result["preview"], "静态")
        self.assertIn('viewBox="0 0 24 24"', result["html"])
        self.assertIn("linearGradient", result["html"])
        self.assertIn("url(#shine)", result["html"])
        self.assertNotIn("onload", result["html"])
        self.assertIn("46vmin", result["css"])

    def test_only_local_interactions(self):
        result = clean(dict(html="""<form action="https://example.invalid">
            <input id="toggle" type="checkbox" oninput="event()">
            <label for="toggle">切换</label>
            <button type="submit" formaction="https://example.invalid">样例</button>
            <a href="https://example.invalid" ping="https://example.invalid">参考</a>
            <script src="https://example.invalid"></script>
            <base href="https://example.invalid"><meta http-equiv="refresh" content="0">
            </form>""", css="#toggle:checked+label{color:teal}"))
        self.assertEqual(result["preview"], "静态")
        self.assertIn("脚本功能不可用", result["reason"])
        self.assertEqual(clean(dict(html='<input type="checkbox">'))["preview"], "交互")
        self.assertIn('type="button"', result["html"])
        self.assertIn('for="toggle"', result["html"])
        for term in ("oninput", "event()", "form", "submit", "ping", "href", "script", "example.invalid", "<meta"):
            self.assertNotIn(term, result["html"])

    def test_animations(self):
        self.assertEqual(clean(dict(html="""<div class="card"></div><style>
        /* Example by @Author */ @keyframes fall{to{opacity:0}}
        .card{animation: fall 1s linear infinite}</style>"""))["preview"], "播放")
        self.assertEqual(clean(dict(html='<button class="hover:bg-blue-500">颜色</button>',
                                    tailwind=True))["preview"], "交互")
        self.assertEqual(clean(dict(html='<div class="x">a</div>', css=".x{color:blue}"))["preview"], "静态")

    def test_no_external_resources_or_sensitive_fields(self):
        for element in (
            '<input type="file">', '<input type="password">', '<canvas></canvas>', '<dialog>确认</dialog>',
            '<iframe src="https://example.invalid"></iframe>',
            '<svg><foreignObject><div>?</div></foreignObject></svg>',
            '<video>视频</video>', '<img src="https://example.invalid">',
            '<svg><path style="fill:url(https://example.invalid)"/></svg>',
            '<svg><use href="//example.invalid/#symbol"/></svg>',
        ):
            with self.subTest(element=element):
                result = clean(dict(html="<div>样例</div>" + element, css="div{color:black}"))
                self.assertEqual((result["preview"], result["html"], result["css"]), ("源码", "", ""))

    def test_block_external_css(self):
        for css in (
            "button{background:url(//example.invalid)}", "button{content:image-set('//example.invalid' 1x)}",
            "button{mask:src('file:///example')}", "@font-face{font-family:Test;src:local('Test')}",
            "@import'//example.invalid';", "</StYle><script></script>", "button{color:red}\0",
            r"button{background:u\72l(//example.invalid)}",
        ):
            with self.subTest(css=css):
                result = clean(dict(html="<button>样例</button>", css=css))
                self.assertEqual((result["preview"], result["html"], result["css"]), ("源码", "", ""))
        cleaned = clean(dict(html="<button>样例</button>",
                             css='@import url("https://example.invalid");button{color:red}'))
        self.assertEqual(cleaned["css"], "button{color:red}")
        self.assertIn("外部样式", cleaned["reason"])

    def test_no_fake_preview(self):
        for data in ({}, {"css": "div{color:red}"}, {"html": "<script>init()</script>"},
                     {"html": '<div id="slot"></div><script>init()</script>', "css": "#slot{height:100%}"},
                     {"html": "<div></div>"}, {"svg": '<svg viewBox="0 0 4 4"></svg>'}):
            with self.subTest(data=data):
                self.assertEqual(clean(data)["preview"], "源码")


if __name__ == "__main__":
    unittest.main()
