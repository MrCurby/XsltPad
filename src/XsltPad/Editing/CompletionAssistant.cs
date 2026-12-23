using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Indentation;

namespace XsltPad.Editing;

/// <summary>
/// Shows proposals while typing, closes tags and quotes, and keeps lines indented. Tab or Enter takes a proposal; without
/// open proposals Tab completes the word or goes to the next empty attribute value.
/// </summary>
public sealed class CompletionAssistant
{
    private readonly TextEditor editor;
    private CompletionWindow? proposalWindow;

    public CompletionAssistant(TextEditor editor)
    {
        this.editor = editor;
        IndentsWhileTyping = true;
        editor.TextArea.TextEntering += OnTextEntering;
        editor.TextArea.TextEntered += OnTextEntered;
        editor.TextArea.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    public bool IsStylesheet { get; set; }

    /// <summary>Otherwise proposals appear only with Tab or Ctrl+Space.</summary>
    public bool ProposesWhileTyping { get; set; } = true;

    public bool ClosesTags { get; set; } = true;

    /// <summary>Otherwise a new line is indented like the one before.</summary>
    public bool IndentsWhileTyping
    {
        get => editor.TextArea.IndentationStrategy is LineIndenter;
        set => editor.TextArea.IndentationStrategy = value ? new LineIndenter() : new DefaultIndentationStrategy();
    }

    /// <summary>Gives the XML input, whose names are offered in the expressions of a stylesheet.</summary>
    public Func<string> InputDocument { get; set; } = () => "";

    private void ShowProposals()
    {
        proposalWindow?.Hide();
        CompletionProposals found = FindProposals();
        if (found.Proposals.Count == 0)
        {
            return;
        }

        var window = new CompletionWindow(editor.TextArea)
        {
            StartOffset = found.Start,
            MinWidth = 260,
            MaxHeight = 240,
        };
        foreach (CompletionProposal proposal in found.Proposals)
        {
            window.CompletionList.CompletionData.Add(new ProposalItem(proposal));
        }

        window.Closed += (_, _) =>
        {
            if (proposalWindow == window)
            {
                proposalWindow = null;
            }
        };
        proposalWindow = window;
        window.Show();
        window.CompletionList.SelectItem(editor.Document.GetText(found.Start, editor.CaretOffset - found.Start));
        if (window.CompletionList.CurrentList is { Count: 0 })
        {
            window.Hide();
        }
    }

    private CompletionProposals FindProposals() =>
        XmlCompletion.ProposalsAt(editor.Text, editor.CaretOffset, IsStylesheet, InputDocument());

    private void OnTextEntering(object? sender, TextInputEventArgs eventArguments)
    {
        // Typing the closing quote goes over the one that completion has already inserted.
        int caret = editor.CaretOffset;
        if (
            eventArguments.Text is "\"" or "'"
            && editor.SelectionLength == 0
            && caret < editor.Document.TextLength
            && editor.Document.GetCharAt(caret) == eventArguments.Text[0]
            && XmlCompletion.IsInAttributeValue(editor.Text, caret)
        )
        {
            proposalWindow?.Hide();
            editor.CaretOffset = caret + 1;
            eventArguments.Handled = true;
        }
    }

    private void OnTextEntered(object? sender, TextInputEventArgs eventArguments)
    {
        if (editor.IsReadOnly || eventArguments.Text is not { Length: 1 } enteredText)
        {
            return;
        }

        if (IndentsWhileTyping && enteredText[0] is ('<' or '/'))
        {
            Apply(SmartIndentation.TagBegun(editor.Text, editor.CaretOffset));
        }

        int caret = editor.CaretOffset;
        switch (enteredText[0])
        {
            case '>':
                if (ClosesTags && XmlCompletion.MissingEndTag(editor.Text, caret) is { } endTag)
                {
                    editor.Document.Insert(caret, endTag);
                    editor.CaretOffset = caret;
                }

                break;
            case '/' when caret > 1 && editor.Document.GetCharAt(caret - 2) == '<':
            case '<' or ' ' or '$' or '@' or '"':
            case var character when proposalWindow is null && char.IsLetter(character) && IsFirstLetterOfWord(caret):
                if (ProposesWhileTyping)
                {
                    ShowProposals();
                }

                break;
        }
    }

    private bool IsFirstLetterOfWord(int caret) =>
        caret < 2 || !XmlScanner.IsNameCharacter(editor.Document.GetCharAt(caret - 2));

    private void OnKeyDown(object? sender, KeyEventArgs eventArguments)
    {
        if (editor.IsReadOnly || proposalWindow is not null)
        {
            // The list of proposals handles the keys itself.
            return;
        }

        if (eventArguments is { Key: Key.Space, KeyModifiers: KeyModifiers.Control })
        {
            ShowProposals();
            eventArguments.Handled = true;
        }
        else if (eventArguments.KeyModifiers == KeyModifiers.None && editor.SelectionLength == 0)
        {
            string text = editor.Text;
            int caret = editor.CaretOffset;
            TextEdit? indentation = eventArguments.Key switch
            {
                _ when !IndentsWhileTyping => null,
                Key.Tab => SmartIndentation.Tab(text, caret),
                Key.Back => SmartIndentation.Backspace(text, caret),
                Key.Delete => SmartIndentation.Delete(text, caret),
                Key.Enter => SmartIndentation.Enter(text, caret),
                _ => null,
            };
            eventArguments.Handled =
                Apply(indentation) || (eventArguments.Key == Key.Tab && (CompleteWord() || GoToNextField()));
        }
    }

    /// <returns>Whether there was something to do.</returns>
    private bool Apply(TextEdit? edit)
    {
        if (edit is not { } change)
        {
            return false;
        }

        editor.Document.Replace(change.Start, change.Length, change.Replacement);
        editor.CaretOffset = change.Caret;
        editor.TextArea.Caret.BringCaretToView();
        return true;
    }

    private bool CompleteWord()
    {
        CompletionProposals found = FindProposals();
        string word = editor.Document.GetText(found.Start, editor.CaretOffset - found.Start);
        List<CompletionProposal> matches = found
            .Proposals.Where(proposal => proposal.Label.StartsWith(word, StringComparison.OrdinalIgnoreCase))
            .ToList();
        // A finished word is left alone, so that Tab can go on to the next field.
        if (word.Length == 0 || matches.Count == 0 || matches.Any(match => match.Insertion == word))
        {
            return false;
        }

        if (matches.Count == 1)
        {
            Insert(editor.TextArea, found.Start, word.Length, matches[0]);
        }
        else
        {
            ShowProposals();
        }

        return true;
    }

    private bool GoToNextField()
    {
        if (XmlCompletion.NextFieldAfter(editor.Text, editor.CaretOffset) is not { } nextField)
        {
            return false;
        }

        editor.CaretOffset = nextField;
        return true;
    }

    private static void Insert(TextArea textArea, int start, int length, CompletionProposal proposal)
    {
        string insertion = proposal.Insertion;
        int caretFromEnd = proposal.CaretFromEnd;
        TextDocument document = textArea.Document;
        // Do not repeat brackets and quotes that are already there.
        foreach (string ending in new[] { "()", "=\"\"", ">" })
        {
            int end = start + length;
            if (
                insertion.EndsWith(ending)
                && end < document.TextLength
                && document.GetCharAt(end) == ending[0]
            )
            {
                insertion = insertion[..^ending.Length];
                caretFromEnd = 0;
            }
        }

        document.Replace(start, length, insertion);
        textArea.Caret.Offset = start + insertion.Length - caretFromEnd;
    }

    private sealed class ProposalItem(CompletionProposal proposal) : ICompletionData
    {
        public IImage? Image => null;

        public string Text => proposal.Label;

        public object Content => proposal.Label;

        public object? Description => null;

        public double Priority => 0;

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs) =>
            Insert(textArea, completionSegment.Offset, completionSegment.Length, proposal);
    }
}
