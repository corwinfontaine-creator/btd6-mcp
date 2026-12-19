# The mod takes screenshots itself and returns a world-to-pixel mapping

Screenshots are captured inside the game at the end of a frame, not by capturing the window from Node. The mod also returns an affine fit from **World Positions** to pixels, so the MCP server can draw the coordinate grid without knowing about cameras. The mod can see the game's own back buffer, so capture does not depend on which monitor the window is on, whether it is covered, or whether D3D12 window capture works. Grid drawing stays in Node (sharp and SVG), where it can be tested without the game.

## Considered Options

- **Window capture from Node** (`node-screenshots`, PrintWindow). Fails on occluded or DX12 windows, and needs a separate camera calibration step.
