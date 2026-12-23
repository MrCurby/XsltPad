# XsltPad

A desktop editor to write and run XSLT 2.0 stylesheets: stylesheets in tabs on the left, editable
XML input and the XML output on the right. Built with [Avalonia](https://avaloniaui.net), so it is meant for
Windows, Linux and macOS.

## Features

- Runs the stylesheet with F5, or automatically while you type ("Live" in the status bar)
- Keeps several stylesheets open; each tab has its own parameters and result
- Proposes elements, attributes, functions, variables, template names and the names in your XML
  input; Tab takes a proposal, adds the main attributes and then goes to the next empty one
- Indents while you type: Enter, Backspace, Delete and Tab in front of a line know where it belongs
- Closes tags, formats and comments XML, folds elements, finds and replaces
- Lists errors, warnings and `xsl:message` output and marks the lines; a click jumps there
- Sets stylesheet parameters (`xsl:param`) and tries XPath expressions on the input
- Opens files by drag and drop, remembers recent files, keeps the encoding of the XML declaration
- Stops endless stylesheets without losing your work
- Shows where elements open and close: lines along each element, and marked tags around the cursor
- Shows Git changes, commits, pushes, pulls and switches branches (needs [Git](https://git-scm.com))
- The output is an editable document, too; give it a new or existing file, and F5 writes to it
- Arrange the window as you like: pick a layout from the menu or drag a pane by its dots
- Light and dark theme; text colors (calm, colorful or strong), text size, line wrapping and the help while typing are in the settings

| Shortcut | Action |
|---|---|
| F5 / Shift+F5 | Run / stop |
| Tab / Ctrl+Space | Complete / show proposals |
| Ctrl+N / Ctrl+W | New tab / close tab |
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous tab |
| Ctrl+O | Open a file in the current pane |
| Ctrl+S / Ctrl+Shift+S | Save / save as |
| Ctrl+F / Ctrl+H | Find / replace |
| Ctrl+Shift+F | Format |
| Ctrl+K | Comment or uncomment |
| F12 / Ctrl+click on a use | Go to the definition of a variable, function, template, key or attribute set, also in other files |
| Ctrl+M / Ctrl+click on a tag | Jump between opening and closing tag |
| Ctrl+G | Go to line |
| Ctrl+L | Next layout |
| Ctrl+, | Settings |
| Ctrl+B | Block lines on or off |
| Ctrl++ / Ctrl+- / Ctrl+mouse wheel | Text size |

`xsl:include`, `xsl:import` and `doc()` with relative paths need a saved stylesheet, because they
start in its folder.

## Build and run

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). The first build takes a little
longer: it downloads Saxon and compiles it to .NET.

```
dotnet run --project src/XsltPad
dotnet test
```

A folder that also runs on computers without .NET (or use `linux-x64`, `osx-arm64`):

```
dotnet publish src/XsltPad -c Release -r win-x64 --self-contained -o publish
```

## How it works

[Saxon-HE 12](https://www.saxonica.com) (Mozilla Public License 2.0) runs the stylesheets, compiled
from Java to .NET by [IKVM](https://github.com/ikvmnet/ikvm). It is an XSLT 3.0 processor that also
runs 2.0 stylesheets, so it does not reject 3.0 features in a `version="2.0"` stylesheet.

Transformations run in a second XsltPad process. A stylesheet that calls itself endlessly crashes
only that process, and the editor starts a new one.
