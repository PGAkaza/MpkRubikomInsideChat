using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;

namespace CorpChatApp.Modules
{
    public sealed class EmojiMessageInput : Emoji.Wpf.RichTextBox
    {
        static EmojiMessageInput()
        {
            EventManager.RegisterClassHandler(typeof(EmojiMessageInput), CommandManager.PreviewExecutedEvent,
                new ExecutedRoutedEventHandler(CopyPlainText));
        }

        public EmojiMessageInput()
        {
            Document.PagePadding = new Thickness(0);
            var paragraph = new Style(typeof(Paragraph));
            paragraph.Setters.Add(new Setter(Paragraph.MarginProperty, new Thickness(0)));
            Document.Resources.Add(typeof(Paragraph), paragraph);
            DataObject.AddPastingHandler(this, PastePlainText);
        }

        // Keep both Unicode emoji and paragraph breaks when reading the rendered document.
        public string Draft
        {
            get => ReadText(Document.ContentStart, Document.ContentEnd);
            set
            {
                new TextRange(Document.ContentStart, Document.ContentEnd).Text = value;
                CaretPosition = Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
            }
        }

        public void InsertLineBreak() => InsertText(Environment.NewLine);

        internal void InsertText(string text)
        {
            var selection = ((System.Windows.Controls.RichTextBox)this).Selection;
            selection.Text = text;
            CaretPosition = selection.End.GetInsertionPosition(LogicalDirection.Forward);
        }

        private static string ReadText(TextPointer start, TextPointer end)
        {
            var text = new StringBuilder();
            bool hasParagraph = start.Paragraph != null;
            for (var position = start; position != null && position.CompareTo(end) < 0;)
            {
                var next = position.GetNextContextPosition(LogicalDirection.Forward);
                switch (position.GetPointerContext(LogicalDirection.Forward))
                {
                    case TextPointerContext.ElementStart:
                        object element = position.GetAdjacentElement(LogicalDirection.Forward);
                        if (element is Paragraph)
                        {
                            if (hasParagraph) text.AppendLine();
                            hasParagraph = true;
                        }
                        else if (element is LineBreak)
                            text.AppendLine();
                        else if (element is Emoji.Wpf.EmojiInline emoji)
                            text.Append(emoji.Text);
                        break;
                    case TextPointerContext.Text:
                        text.Append(new TextRange(position, next.CompareTo(end) <= 0 ? next : end).Text);
                        break;
                }
                position = next;
            }
            return text.ToString();
        }

        private static void CopyPlainText(object sender, ExecutedRoutedEventArgs e)
        {
            bool cut = e.Command == ApplicationCommands.Cut;
            if (!cut && e.Command != ApplicationCommands.Copy) return;
            var editor = (EmojiMessageInput)sender;
            e.Handled = true;
            if (editor.Selection.IsEmpty) return;
            try
            {
                Clipboard.SetText(ReadText(editor.Selection.Start, editor.Selection.End));
                if (cut && !editor.IsReadOnly) ((System.Windows.Controls.RichTextBox)editor).Selection.Text = string.Empty;
            }
            catch (ExternalException)
            {
                // Leave the selection intact when the clipboard is busy.
            }
        }

        private static void PastePlainText(object sender, DataObjectPastingEventArgs e)
        {
            if (e.DataObject.GetDataPresent(DataFormats.UnicodeText))
                e.FormatToApply = DataFormats.UnicodeText;
            else if (e.DataObject.GetDataPresent(DataFormats.Text))
                e.FormatToApply = DataFormats.Text;
            else
                e.CancelCommand();
        }
    }
}
