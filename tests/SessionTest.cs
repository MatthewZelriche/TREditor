using GdUnit4;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class SessionTest
{
    [TestCase]
    public void ContainsDocumentAndIndependentEditorState()
    {
        Document document = new();
        Session session = new(document);
        Session otherSession = new(new Document());

        AssertThat(ReferenceEquals(session.Document, document)).IsTrue();
        AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Object);
        AssertThat(otherSession.Selection.Mode).IsEqual(SelectionMode.Object);
        AssertThat(ReferenceEquals(session.Commands, otherSession.Commands)).IsFalse();
    }
}
