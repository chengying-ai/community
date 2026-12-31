"""离线片段重建。只用于单独的无脚本 CSP sandbox 响应，禁止嵌入宿主 DOM。

不把「来源有许可」当作可执行依据。仅重建固定词表里的元素及属性，CSS
仅允许页内资源引用。上游源码不变，缺依赖或无法断定净化安全时仅供看源码。
"""

import re
from html import escape
from html.parser import HTMLParser


def _words(text):
    return set(text.split())


_HTML = _words("""
    a abbr address article aside b bdi bdo blockquote br button caption cite
    code col colgroup data dd del details dfn div dl dt em fieldset figcaption
    figure footer h1 h2 h3 h4 h5 h6 header hr i input ins kbd label legend
    li main mark menu meter nav ol optgroup option output p pre progress q
    s samp section select small span strong sub summary sup table tbody td
    textarea tfoot th thead time tr u ul var wbr
""")
_VOID = _words("br col hr input wbr")
_EXCLUDE = _words("""
    audio canvas embed iframe math noscript object picture portal script template
    video xmp foreignobject animate animatemotion animatetransform set
    image feimage mpath use
""")
_SKIP = _words("audio canvas iframe math noscript object picture portal script template video xmp foreignobject head title metadata")
_HTML_ATTRIBUTES = _words("""
    id class title role dir lang hidden for min max step value placeholder checked
    disabled required readonly selected multiple open rows cols size width height
    maxlength minlength start reversed colspan rowspan scope low high optimum
    datetime
""")
_INPUT_TYPES = _words("text search checkbox radio range number button email tel")
_SVG_TAGS = {word.lower(): word for word in """
    svg g symbol defs path circle ellipse rect line polyline polygon
    clipPath mask title desc linearGradient radialGradient stop text tspan
    filter feGaussianBlur feOffset feColorMatrix feBlend feFlood feComposite
    feMerge feMergeNode feMorphology pattern marker
""".split()}
_SVG_ATTRIBUTES = {word.lower(): word for word in """
    id class role xmlns viewBox preserveAspectRatio width height x y x1 x2 y1 y2
    dx dy cx cy r rx ry fx fy d points pathLength fill fill-rule fill-opacity
    clip-rule clip-path stroke stroke-dasharray stroke-dashoffset stroke-width
    stroke-linecap stroke-linejoin stroke-miterlimit stroke-opacity shape-rendering
    transform transform-origin opacity vector-effect color focusable
    gradientUnits gradientTransform spreadMethod offset stop-color stop-opacity
    mask maskUnits maskContentUnits clipPathUnits filter filterUnits primitiveUnits
    in in2 result mode operator values type k1 k2 k3 k4 radius stdDeviation
    flood-opacity flood-color color-interpolation-filters patternUnits
    patternContentUnits patternTransform marker-start marker-mid marker-end
    markerWidth markerHeight markerUnits refX refY orient text-anchor font-size
    font-family font-weight dominant-baseline letter-spacing visibility display
""".split()}
_GRAPHICS = _words("path circle ellipse rect line polyline polygon text")
_FRAGMENT = re.compile(r"""(?i)\burl\(\s*(['"]?)#[\w.:-]+\1\s*\)""")
_RESOURCES = re.compile(
    r"(?i)(?:\\|@|(?:url|src|image-set|image|element|paint|local|expression)\s*\("
    r"|(?:-moz-binding|behavior)\s*:|(?<![.\w-])(?:https?|ftp|data|file|javascript|blob)\s*:)"
)
_AT_RULES = re.compile(
    r"(?i)@(?:(?:-webkit-|-moz-|-o-)?keyframes|media|supports|layer|container|"
    r"starting-style|property|scope)\b"
)
_CSS_COMMENT = re.compile(r"/\*.*?\*/", re.S)
_CSS_IMPORT = re.compile(r"""(?i)@import\s+(?:"[^"\n]*"|'[^'\n]*'|url\([^()]*\))[^;{}]*;""")
_CSS_KEYFRAME = re.compile(r"(?i)@(?:-webkit-|-moz-)?keyframes\b")
_CSS_ANIMATION = re.compile(r"(?i)\banimation(?:-name)?\s*:\s*(?!none\b)\S")
_CSS_EVENT = re.compile(r"(?i):(?:hover|active|focus(?:-within|-visible)?|checked|focus-visible)\b")
_UTILITY_EVENT = re.compile(r"(?:^|[\s:])(?:group-|peer-)?(?:hover|active|focus(?:-within|-visible)?|checked):")
_CONTROL = re.compile(r"[\x00-\x08\x0b\x0e-\x1f\x7f]")


class _Unavailable(Exception):
    pass


def _validate(value, sheet=False):
    if _CONTROL.search(value) or re.search(r"<[/!]", value):
        raise _Unavailable("样式包含异常控制字符或 HTML 边界")
    # 同时检查原文与去掉注释的形式。禁止 CSS 转义，避免重构转义出的资源函数。
    without_comments = _CSS_COMMENT.sub("", value)
    for raw in (value, without_comments):
        compact = _FRAGMENT.sub("", raw)
        if sheet:
            compact = _AT_RULES.sub("", compact)
        if _RESOURCES.search(compact):
            raise _Unavailable("样式含外部资源或未支持的 CSS 语法")
    return value


class _Fragment(HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.parts = []
        self.stack = []
        self.skip = None
        self.in_style = False
        self.styles = []
        self.tags = set()
        self.classes = []
        self.inline = []
        self.omitted = set()
        self.graphic = self.content = self.control = False

    def handle_starttag(self, tag, attrs):
        if self.skip:
            return
        if tag == "dialog":
            raise _Unavailable("弹窗依赖脚本控制，未开放执行")
        if tag in _EXCLUDE or tag == "img":
            self.omitted.add("脚本" if tag == "script" else "嵌入资源")
        if tag in _SKIP and not (tag == "title" and "svg" in self.stack):
            self.skip = tag
            return
        if tag == "style":
            self.in_style = True
            return
        if tag == "form":
            tag = "div"
            self.omitted.add("表单提交")
        svg = tag == "svg" or "svg" in self.stack
        if svg:
            if tag not in _SVG_TAGS:
                return
            self.graphic |= tag in _GRAPHICS
        elif tag not in _HTML:
            return
        if len(self.stack) >= 128 or len(self.parts) >= 25000 or len(attrs) > 128:
            raise _Unavailable("结构超出预览上限")
        output = []
        values = dict(attrs)
        if tag == "input":
            field_type = (values.get("type") or "text").strip().lower()
            if field_type not in _INPUT_TYPES:
                self.omitted.add("敏感输入控件")
                return
            output.append(f'type="{field_type}" autocomplete="off"')
            if field_type == "radio":
                group = escape(values.get("name") or "default", quote=True)
                output.append(f'name="group-{group}"')
            self.control |= field_type != "button" and "disabled" not in values and "readonly" not in values
        if tag == "button":
            output.append('type="button"')
        if tag in ("textarea", "select"):
            output.append('autocomplete="off"')
            self.control |= "disabled" not in values and "readonly" not in values
        for key, value in values.items():
            value = value or ""
            if key.startswith("on"):
                self.omitted.add("脚本")
                continue
            if key == "style":
                self.inline.append(_validate(value))
            elif key == "xmlns" and svg:
                value = "http://www.w3.org/2000/svg"
            elif svg and key in _SVG_ATTRIBUTES:
                key = _SVG_ATTRIBUTES[key]
                if key not in ("class", "id"):
                    _validate(value)
            elif re.fullmatch(r"(?:data|aria)-[a-z0-9_-]+", key):
                if _RESOURCES.search(value):
                    continue
            elif svg or key not in _HTML_ATTRIBUTES:
                continue
            if key == "class":
                self.classes.append(value)
            output.append(f'{key}="{escape(value, quote=True)}"')
        self.tags.add(tag)
        name = _SVG_TAGS[tag] if svg else tag
        self.parts.append("<" + " ".join([name, *output]) + ">")
        if tag not in _VOID:
            self.stack.append(tag)

    def handle_endtag(self, tag):
        if self.skip:
            if tag == self.skip:
                self.skip = None
            return
        if tag == "style":
            self.in_style = False
            return
        if tag == "form":
            tag = "div"
        if tag not in self.stack:
            return
        while self.stack:
            name = self.stack.pop()
            self.parts.append("</" + _SVG_TAGS.get(name, name) + ">")
            if name == tag:
                break

    def handle_data(self, data):
        if self.skip:
            return
        if self.in_style:
            self.styles.append(data)
            return
        self.content |= bool(data.strip()) and "svg" not in self.stack
        self.parts.append(escape(data, quote=False))

    def render(self):
        self.close()
        if self.stack:
            self.handle_endtag(self.stack[0])
        return "".join(self.parts).strip()


def _reference(reason):
    return dict(html="", css="", preview="源码", reason=reason)


def clean(d: dict) -> dict:
    """将一个实现变体转换成无脚本、无跨文档资源的片段。"""
    markup = d.get("svg") or d.get("html") or ""
    css = d.get("css") or ""
    if not isinstance(markup, str) or not isinstance(css, str) or not markup.strip():
        return _reference(d.get("reason") or "未提供可独立离线渲染的 HTML 或 SVG 片段")
    if len(markup) + len(css) > 512 * 1024:
        return _reference("片段超过 512 KiB 预览上限")
    parser = _Fragment()
    try:
        parser.feed(markup)
        html = parser.render()
        # 去掉作者注释里的链接、邮箱等；原始文件及署名仍在来源记录中保留。
        css = _CSS_COMMENT.sub(" ", "\n".join([*parser.styles, css])).strip()
        if _CSS_IMPORT.search(css):
            parser.omitted.add("外部样式")
            css = _CSS_IMPORT.sub("", css).strip()
        css = _validate(css, sheet=True)
    except _Unavailable as error:
        return _reference(str(error))
    except (ValueError, AssertionError, RecursionError):
        return _reference("HTML 或 SVG 无法可靠解析")

    if "嵌入资源" in parser.omitted:
        return _reference("包含未核准的媒体、画布或不支持的嵌入资源")
    if "敏感输入控件" in parser.omitted:
        return _reference("含口令、文件或未开放的输入控件")
    if not parser.tags or not html:
        return _reference("没有可安全显示的元素")
    if d.get("svg"):
        if not parser.graphic:
            return _reference("SVG 缺少可离线绘制的图元")
        css += "\nbody>svg{display:block;width:min(46vmin,144px);height:min(46vmin,144px)}"
        return dict(html=html, css=css, preview="静态", reason="本地 SVG 图形参考，未执行脚本或时间轴")
    classes = " ".join(parser.classes)
    style = _CSS_COMMENT.sub("", "\n".join([css, *parser.inline]))
    utility = bool(d.get("tailwind"))
    if d.get("scriptRemoved"):
        parser.omitted.add("脚本")
    if d.get("repo") == "uiverse-io/galaxy" and not css and not utility:
        return _reference("缺少配套样式或未编译 Tailwind 依赖")
    if not (parser.graphic or parser.control or parser.content):
        if "脚本" in parser.omitted:
            return _reference("内容需要运行脚本才能生成")
        if not (style.strip() or (utility and classes.strip())):
            return _reference("移除嵌入资源后缺少可见内容")
    if not (parser.graphic or style.strip() or utility or parser.control or "details" in parser.tags):
        return _reference("只有标签或文字，缺少预览样式")
    if "脚本" in parser.omitted:
        preview, reason = "静态", "仅保留页面结构和样式，原脚本功能不可用"
    elif parser.control or {"details", "summary"} <= parser.tags or _CSS_EVENT.search(style) or (
        utility and _UTILITY_EVENT.search(classes)
    ):
        preview, reason = "交互", "仅保留原生控件或 CSS 状态变化，不执行脚本或跳转"
    elif (_CSS_KEYFRAME.search(style) and _CSS_ANIMATION.search(style)) or (
        utility and re.search(r"\banimate-(?:spin|ping|pulse|bounce)\b", classes)
    ):
        preview, reason = "播放", "使用本地 CSS 动画"
    else:
        preview, reason = "静态", "本地样式参考，不执行脚本或跳转"
    if parser.omitted:
        reason += "，已移除" + "、".join(sorted(parser.omitted))
    if utility and d.get("repo") == "uiverse-io/galaxy":
        reason += "，历史 Tailwind 类由本地版本编译，效果可能有差异"
    return dict(html=html, css=css, preview=preview, reason=reason)
