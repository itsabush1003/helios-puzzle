using System.Collections;
using NUnit.Framework;
using HeliosHarmaElaseos.Model;

namespace HeliosHarmaElaseos.Tests.Editor
{
    /// <summary>
    /// Unit tests for the GridData class.
    /// </summary>
    public class GridDataTestScript
    {
        // A Test behaves as an ordinary method
        [Test]
        public void GridDataTestScriptSimplePasses()
        {
            // Use the Assert class to test conditions
            var grid = new GridData(6);
            Assert.AreEqual(12, grid.Width);
            Assert.AreEqual(6, grid.Height);

            // Test setting and getting blocks
            grid.SetBlock(0, 0, BlockType.Sunspot);
            Assert.AreEqual(BlockType.Sunspot, grid.GetBlock(0, 0));

            // Test toroidal wrapping
            grid.SetBlock(-1, -1, BlockType.PhotoSphere);
            Assert.AreEqual(BlockType.PhotoSphere, grid.GetBlock(11, 5)); // Wrapped coordinates

            // Test pole row wrapping
            grid.SetBlock(0, -1, BlockType.Special);
            Assert.AreEqual(BlockType.Special, grid.GetBlock(6, 5)); // Wrapped coordinates with offset
        }
        // Use the Assert class to test conditions

        [Test]
        public void Constructor_ShouldAcceptValidDimensions()
        {
            var grid = new GridData(8);

            Assert.AreEqual(16, grid.Width);
            Assert.AreEqual(8, grid.Height);
        }

        [Test]
        public void Constructor_ShouldRejectInvalidDimensions()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new GridData(4));
        }

        [Test]
        public void SetBlock_And_GetBlock_ShouldWrapX()
        {
            var grid = new GridData(8);
            grid.SetBlock(15, 0, BlockType.Sunspot);

            Assert.AreEqual(BlockType.Sunspot, grid.GetBlock(15, 0));
            Assert.AreEqual(BlockType.Sunspot, grid.GetBlock(-1, 0));
        }

        [Test]
        public void Clear_ShouldResetAllCellsToEmpty()
        {
            var grid = new GridData(8);
            grid.SetBlock(0, 0, BlockType.Sunspot);

            grid.Clear();

            Assert.AreEqual(BlockType.Empty, grid.GetBlock(0, 0));
        }

        [Test]
        public void Initialize_ShouldFillWithSunspots()
        {
            var grid = new GridData(8);

            grid.Initialize();

            Assert.AreEqual(BlockType.PhotoSphere, grid.GetBlock(0, 0));
            Assert.AreEqual(BlockType.PhotoSphere, grid.GetBlock(15, 7));
        }

        // A UnityTest behaves like a coroutine in Play Mode. In Edit Mode you can use
        // `yield return null;` to skip a frame.
        // [UnityTest]
        public IEnumerator GridDataTestScriptWithEnumeratorPasses()
        {
            // Use the Assert class to test conditions.
            // Use yield to skip a frame.
            yield return null;
        }
    }
}
