// 将结构化 Markdown 转换为排版规范的 Word 文档（A4、原生表格、中文混排）
// 用法: node build_docx.js <input.md> <output.docx> [页眉标题]
const fs = require("fs");
const path = require("path");
const {
  Document, Packer, Paragraph, TextRun, Table, TableRow, TableCell,
  Header, Footer, AlignmentType, LevelFormat, HeadingLevel, BorderStyle,
  WidthType, ShadingType, PageNumber, VerticalAlign,
} = require("docx");

const CJK = "Microsoft YaHei";
const ASCII = "Arial";
const MONO = "Consolas";
const CONTENT_WIDTH = 9638; // A4 11906 - 左右各 1134
const BODY = 21;            // 10.5pt
const TABLE_SIZE = 18;      // 9pt
const CODE_SIZE = 17;       // 8.5pt

const FONT = { ascii: ASCII, hAnsi: ASCII, eastAsia: CJK };

const [, , inFile, outFile, headerTitle] = process.argv;
if (!inFile || !outFile) {
  console.error("usage: node build_docx.js <input.md> <output.docx> [header]");
  process.exit(1);
}

const lines = fs.readFileSync(inFile, "utf8").replace(/\r\n/g, "\n").split("\n");

// ---------- 行内解析：**加粗** 与 `代码` ----------
function inlineRuns(text, base) {
  const runs = [];
  const re = /(\*\*[^*]+\*\*|`[^`]+`)/g;
  let last = 0, m;
  while ((m = re.exec(text)) !== null) {
    if (m.index > last) runs.push(new TextRun({ ...base, text: text.slice(last, m.index) }));
    const tok = m[0];
    if (tok.startsWith("**")) {
      runs.push(new TextRun({ ...base, text: tok.slice(2, -2), bold: true }));
    } else {
      runs.push(new TextRun({
        ...base, text: tok.slice(1, -1), font: { ascii: MONO, hAnsi: MONO, eastAsia: CJK },
        size: (base.size || BODY) - 2,
      }));
    }
    last = m.index + tok.length;
  }
  if (last < text.length) runs.push(new TextRun({ ...base, text: text.slice(last) }));
  if (runs.length === 0) runs.push(new TextRun({ ...base, text: "" }));
  return runs;
}

// ---------- 表格 ----------
const BORDER = { style: BorderStyle.SINGLE, size: 4, color: "BFBFBF" };
const CELL_BORDERS = { top: BORDER, bottom: BORDER, left: BORDER, right: BORDER };
const CELL_MARGINS = { top: 60, bottom: 60, left: 100, right: 100 };

function columnWidthsFor(n) {
  if (n === 2) return [3100, 6538];
  if (n === 3) return [2200, 3300, 4138];
  if (n === 4) return [1700, 2300, 2800, 2838];
  if (n === 5) return [1400, 1900, 2200, 2000, 2138];
  const w = Math.floor(CONTENT_WIDTH / n);
  return new Array(n).fill(w);
}

function splitRow(line) {
  const t = line.trim().replace(/^\|/, "").replace(/\|$/, "");
  return t.split("|").map((s) => s.trim());
}

function buildTable(rows) {
  const cols = Math.max(...rows.map((r) => r.length));
  const widths = columnWidthsFor(cols);
  const out = rows.map((cells, ri) => {
    const isHead = ri === 0;
    const tcs = [];
    for (let i = 0; i < cols; i++) {
      const text = cells[i] === undefined ? "" : cells[i];
      const runs = inlineRuns(text, {
        font: FONT, size: TABLE_SIZE, bold: isHead, color: isHead ? "1F3864" : "1A1A1A",
      });
      tcs.push(new TableCell({
        borders: CELL_BORDERS,
        width: { size: widths[i], type: WidthType.DXA },
        shading: isHead ? { fill: "DEEAF6", type: ShadingType.CLEAR } : undefined,
        margins: CELL_MARGINS,
        verticalAlign: VerticalAlign.CENTER,
        children: [new Paragraph({ spacing: { before: 20, after: 20, line: 260 }, children: runs })],
      }));
    }
    return new TableRow({ cantSplit: true, tableHeader: isHead, children: tcs });
  });
  return new Table({
    width: { size: CONTENT_WIDTH, type: WidthType.DXA },
    columnWidths: widths,
    rows: out,
  });
}

// ---------- 主循环 ----------
const children = [];
let i = 0;
let titleSeen = false;

while (i < lines.length) {
  const raw = lines[i];
  const line = raw.replace(/\s+$/, "");

  if (line.trim() === "") { i++; continue; }

  // 代码块
  if (line.trim().startsWith("```")) {
    i++;
    const buf = [];
    while (i < lines.length && !lines[i].trim().startsWith("```")) { buf.push(lines[i]); i++; }
    i++;
    const runs = [];
    buf.forEach((ln, idx) => {
      runs.push(new TextRun({
        text: ln === "" ? " " : ln,
        break: idx === 0 ? 0 : 1,
        font: { ascii: MONO, hAnsi: MONO, eastAsia: CJK },
        size: CODE_SIZE, color: "1A1A1A",
      }));
    });
    children.push(new Paragraph({
      spacing: { before: 80, after: 120, line: 240 },
      indent: { left: 200 },
      shading: { fill: "F2F2F2", type: ShadingType.CLEAR },
      children: runs.length ? runs : [new TextRun({ text: " ", font: FONT, size: CODE_SIZE })],
    }));
    continue;
  }

  // 标题
  const hm = /^(#{1,4})\s+(.*)$/.exec(line);
  if (hm) {
    const level = hm[1].length;
    const text = hm[2].trim();
    // 文档标题用独立标题块，正文标题整体上提一级，保证 Word 导航层级从一级开始
    const map = { 1: HeadingLevel.HEADING_1, 2: HeadingLevel.HEADING_1, 3: HeadingLevel.HEADING_2, 4: HeadingLevel.HEADING_3 };
    if (!titleSeen && level === 1) {
      titleSeen = true;
      children.push(new Paragraph({
        alignment: AlignmentType.CENTER,
        spacing: { before: 0, after: 200 },
        children: [new TextRun({ text, bold: true, size: 40, font: FONT, color: "1F3864" })],
      }));
    } else {
      children.push(new Paragraph({
        heading: map[level],
        pageBreakBefore: false,
        children: [new TextRun({ text, bold: true, font: FONT })],
      }));
    }
    i++;
    continue;
  }

  // 表格
  if (line.trim().startsWith("|") && i + 1 < lines.length && /^\s*\|[\s:|-]+\|\s*$/.test(lines[i + 1])) {
    const rows = [splitRow(line)];
    i += 2;
    while (i < lines.length && lines[i].trim().startsWith("|")) { rows.push(splitRow(lines[i])); i++; }
    children.push(buildTable(rows));
    children.push(new Paragraph({ spacing: { before: 0, after: 120 }, children: [new TextRun({ text: "", size: 2 })] }));
    continue;
  }

  // 列表
  const lm = /^(\s*)([-*]|\d+\.)\s+(.*)$/.exec(line);
  if (lm) {
    const indent = lm[1].length;
    const ordered = /\d/.test(lm[2]);
    const level = indent >= 4 ? 2 : indent >= 2 ? 1 : 0;
    const ref = ordered ? (level === 0 ? "ol" : "ol2") : (level === 0 ? "ul" : "ul2");
    children.push(new Paragraph({
      numbering: { reference: ref, level: level >= 2 ? 1 : 0 },
      spacing: { before: 20, after: 20, line: 300 },
      children: inlineRuns(lm[3], { font: FONT, size: BODY, color: "1A1A1A" }),
    }));
    i++;
    continue;
  }

  // 分隔线
  if (/^-{3,}$/.test(line.trim())) { i++; continue; }

  // 普通段落
  children.push(new Paragraph({
    spacing: { before: 40, after: 80, line: 320 },
    indent: { firstLine: 0 },
    children: inlineRuns(line, { font: FONT, size: BODY, color: "1A1A1A" }),
  }));
  i++;
}

const doc = new Document({
  creator: "QuickSnap 开发组",
  title: headerTitle || "QuickSnap 详细设计说明书",
  description: "QuickSnap 办公工具扩展详细设计说明书",
  styles: {
    default: { document: { run: { font: FONT, size: BODY, color: "1A1A1A" } } },
    paragraphStyles: [
      {
        id: "Heading1", name: "Heading 1", basedOn: "Normal", next: "Normal", quickFormat: true,
        run: { size: 32, bold: true, color: "1F3864", font: FONT },
        paragraph: { spacing: { before: 320, after: 160 }, outlineLevel: 0, keepNext: false, keepLines: false },
      },
      {
        id: "Heading2", name: "Heading 2", basedOn: "Normal", next: "Normal", quickFormat: true,
        run: { size: 27, bold: true, color: "2E5496", font: FONT },
        paragraph: { spacing: { before: 240, after: 120 }, outlineLevel: 1, keepNext: false, keepLines: false },
      },
      {
        id: "Heading3", name: "Heading 3", basedOn: "Normal", next: "Normal", quickFormat: true,
        run: { size: 23, bold: true, color: "1A1A1A", font: FONT },
        paragraph: { spacing: { before: 200, after: 100 }, outlineLevel: 2, keepNext: false, keepLines: false },
      },
      {
        id: "Heading4", name: "Heading 4", basedOn: "Normal", next: "Normal", quickFormat: true,
        run: { size: 21, bold: true, color: "404040", font: FONT },
        paragraph: { spacing: { before: 160, after: 80 }, outlineLevel: 3, keepNext: false, keepLines: false },
      },
    ],
  },
  numbering: {
    config: [
      { reference: "ul", levels: [
        { level: 0, format: LevelFormat.BULLET, text: "•", alignment: AlignmentType.LEFT,
          style: { paragraph: { indent: { left: 480, hanging: 240 } } } },
        { level: 1, format: LevelFormat.BULLET, text: "◦", alignment: AlignmentType.LEFT,
          style: { paragraph: { indent: { left: 900, hanging: 240 } } } },
      ] },
      { reference: "ul2", levels: [
        { level: 0, format: LevelFormat.BULLET, text: "•", alignment: AlignmentType.LEFT,
          style: { paragraph: { indent: { left: 480, hanging: 240 } } } },
      ] },
      { reference: "ol", levels: [
        { level: 0, format: LevelFormat.DECIMAL, text: "%1.", alignment: AlignmentType.LEFT,
          style: { paragraph: { indent: { left: 480, hanging: 240 } } } },
        { level: 1, format: LevelFormat.LOWER_LETTER, text: "%2)", alignment: AlignmentType.LEFT,
          style: { paragraph: { indent: { left: 900, hanging: 240 } } } },
      ] },
      { reference: "ol2", levels: [
        { level: 0, format: LevelFormat.DECIMAL, text: "%1.", alignment: AlignmentType.LEFT,
          style: { paragraph: { indent: { left: 480, hanging: 240 } } } },
      ] },
    ],
  },
  sections: [{
    properties: {
      page: {
        size: { width: 11906, height: 16838 },
        margin: { top: 1134, right: 1134, bottom: 1134, left: 1134, header: 680, footer: 680 },
      },
    },
    headers: {
      default: new Header({
        children: [new Paragraph({
          alignment: AlignmentType.CENTER,
          children: [new TextRun({ text: headerTitle || "QuickSnap 详细设计说明书", size: 16, color: "808080", font: FONT })],
        })],
      }),
    },
    footers: {
      default: new Footer({
        children: [new Paragraph({
          alignment: AlignmentType.CENTER,
          children: [
            new TextRun({ text: "第 ", size: 16, color: "808080", font: FONT }),
            new TextRun({ children: [PageNumber.CURRENT], size: 16, color: "808080", font: FONT }),
            new TextRun({ text: " 页", size: 16, color: "808080", font: FONT }),
          ],
        })],
      }),
    },
    children,
  }],
});

Packer.toBuffer(doc).then((buffer) => {
  fs.writeFileSync(outFile, buffer);
  console.log("OK ->", outFile, (buffer.length / 1024).toFixed(1) + " KB, paragraphs=" + children.length);
});
