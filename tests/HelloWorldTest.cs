using GdUnit4;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class HelloWorldTest
{
    [TestCase]
    public void SaysHello()
    {
        AssertThat("Hello, World!").IsEqual("Hello, World!");
    }
}
