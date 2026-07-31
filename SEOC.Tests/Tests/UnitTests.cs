using NUnit.Framework;
using FluentAssertions;

namespace SEOC.Tests.Tests
{
    [TestFixture]
    public class UnitTests
    {
        [Test]
        public void SampleUnitTest()
        {
            // Arrange
            var expected = 42;
            
            // Act
            var actual = 6 * 7;
            
            // Assert
            actual.Should().Be(expected);
        }

        [Test]
        public void StringManipulationTest()
        {
            // Arrange
            var input = "SEOC";
            
            // Act
            var result = input.ToLower();
            
            // Assert
            result.Should().Be("seoc");
            result.Should().NotBeNullOrEmpty();
            result.Should().HaveLength(4);
        }
    }
}
