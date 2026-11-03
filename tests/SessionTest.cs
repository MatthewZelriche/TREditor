using GdUnit4;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class SessionTest
{
    [TestCase]
    public void ContainsDocumentAndIndependentSelectionState()
    {
        Document document = new();
        Session session = new(document);

        AssertThat(ReferenceEquals(session.Document, document)).IsTrue();
        AssertThat(session.Selection.Mode).IsEqual(SelectionMode.Object);
        AssertThat(new Session(new Document()).Selection.Mode).IsEqual(SelectionMode.Object);
    }
}
