# Changelog

What a game must change when it updates the library. One line for each public type that was renamed, merged or removed: the old name, the new name, and what to change in code or in a saved file. Newest at the bottom.

- `ISpatialPort` now extends `IGraphPort`, and `ISpatialNodeTemplate` extends `INodeTemplate`: a game's door or room class that has a size must implement the graph members too (name, type; template id, ports, role). A class that already implements both needs no change.
- `PortCompatibility.Matches` no longer throws for a door without a size: it judges that pair by type. Two doors with a size now also need one height (`ElevationCells`).
- Floor generation joins rooms only through doors that fit by type, width and height, and a loop now leaves and rejoins by the fitting doors nearest each other. A seed with a loop can give another floor; re-make any floor a game saved from a seed.
