// App files allow comments, trailing commas and a byte order mark (JSON with comments).

const TRAILING = /\s*(\/\/[^\n]*(\n|$)\s*|\/\*[\s\S]*?\*\/\s*)*[}\]]/y;

export function parseJsonc(text: string): unknown {
  let out = '';
  let i = 0;
  const s = text.charCodeAt(0) === 0xfeff ? text.slice(1) : text;
  while (i < s.length) {
    const c = s[i];
    if (c === '"') {
      let j = i + 1;
      while (j < s.length && s[j] !== '"') j += s[j] === '\\' ? 2 : 1;
      out += s.slice(i, j + 1);
      i = j + 1;
    } else if (c === '/' && s[i + 1] === '/') {
      while (i < s.length && s[i] !== '\n') i++;
    } else if (c === '/' && s[i + 1] === '*') {
      i = s.indexOf('*/', i + 2);
      i = i < 0 ? s.length : i + 2;
    } else {
      TRAILING.lastIndex = i + 1;
      if (c !== ',' || !TRAILING.test(s)) out += c;
      i++;
    }
  }
  return JSON.parse(out);
}
