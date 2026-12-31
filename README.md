# SmartTags

SmartTags is a Revit add-in that replaces the default tag placement workflow with a streamlined UI for intelligent tag placement with collision detection, direction-based tag type selection, and batch operations.

## Features

- **Smart Tag Placement**: Select an element category and matching tag family/type from the current model. The tag family + type list has a search field: type to filter (every word must match), Enter picks the first match, Down moves into the list, Esc closes. The lists follow the active project: they reload when another project becomes active or a tag family is loaded
- **Learn From Existing Tags**: With the switch at the top on, there is nothing to set up: SmartTags reads how the project is tagged already and tags the rest the same way. See [Learning from existing tags](#learning-from-existing-tags)
- **Compact, Apple-style UI**: Shares the Sentinel design system (system type scale, dark and light appearance, collapsible section cards, native Windows frame). The Placement card groups direction (segmented control), leader, orientation and a 9-point anchor picker
- **Active Selection Mode**: Click-to-tag workflow with duplicate detection and category filtering. A click that gives no tag, or not the expected one, says why in the feedback line
- **Linked Models**: With `Include elements from links` on, Tag all, Tag selected and Active Selection also tag elements in loaded Revit links
- **Direction-Based Tag Types**: Automatically select different tag types based on placement direction (Left/Right/Up/Down). `Check` finds them by a direction word in the type name, in English (`Left`, `Right`, `Up`, `Down`) or Estonian (such as `Vasakul`, `Paremal`, `Üleval`, `All`). Only whole words count, so `Group` is not an `Up` type. Variants of the chosen tag type come first, then other types of its family. Types of other families only count when the chosen family has none and they contain the keyword
- **Anchor Point Selection**: Choose from 9 anchor positions (corners, edges, center) for precise tag placement
- **Leader Controls**: Configure leader usage, length (with mm suffix), type (Attached/Free end)
- **Orientation & Rotation**: Set tag orientation (Horizontal, Vertical or Model) and rotation angle (with ° suffix), with optional element rotation detection: the placement direction then turns with each element, so that for example every tag is in front of its device. `Horizontal` and `Vertical` tags stay as they are, `Model` tags turn with the element
- **Presets**: Save the current settings under a name (`+`), delete the selected preset (`−`, asks first), export it to a JSON file, or load a preset from a JSON file (a preset with the same name can be replaced). Delete and export are available once a preset is selected. When the preset's tag type is not in the open project, a message asks for another one; the missing type alone does not count as a change to the preset. When the window opens, the last session's settings are restored and the preset they came from is shown but not re-applied. Switching to another preset or closing the window while the settings differ from the shown preset asks whether to save the changes to it first (Save / Don't save / Cancel; Don't save on close restores the preset's values for next time), and saving under an existing name asks before replacing it
- **User Preferences**: Persistent settings including window position, theme, card expansion states, and all placement parameters
- **Batch Operations**: Tag all elements or selected elements with the same settings. With `Skip tagged` on, elements that already have a tag of the chosen category in the view are left out (Tag all, Tag selected and Active Selection). The result also counts the elements that could not be tagged and gives the first reason
- **Retag and Normalize**: Bring tags placed with SmartTags in line with the current settings, automatically or with a question for each change:
  - `Retag selected` works on selected tags and on the tags of selected elements. It applies the chosen tag type, position, leader, orientation and rotation
  - `Normalize view` does the same for every SmartTags tag in the view, including tags moved by hand, but only switches the tag type between the direction variants of the chosen type
  - Tags that are already right are left alone, and moved tags stay clear of each other
- **Collision Detection**: Intelligent collision avoidance system with spatial indexing:
  - Uses the size of tags and elements as drawn in the view. Invisible parts of a family do not count, such as symbols and tag frames of its other types
  - Avoids other tags, walls, doors, furniture, equipment and devices (fire alarm, data, security, lighting and others), also in loaded links. Floors, roofs and ceilings do not count
  - Works in every Revit language
  - Configurable gap buffer (default 1mm) between tags and obstacles
  - Keeps the chosen side when moving a little further out is enough, else takes the opposite side, then the other two sides, then the closest free position around the element
  - When nothing is free, takes the position that covers the least and says so in the result
  - Works with all tagging workflows (batch, selection, active selection, retag)
- **Subtle Motion**: Sections reveal with a short fade-and-settle and the window resizes to fit; motion falls back to fades when Windows animation effects are off
- **In-Window Messages**: Validation messages, results and the preset name prompt appear in a sheet inside the window instead of separate dialogs; the result of the last placement shows in a feedback line above the action bar
- **Window Position Memory**: Window reopens at the last saved position

## Supported Revit Versions

SmartTags uses multi-targeting to support multiple Revit versions:
- **Revit 2024**: .NET Framework 4.8 (`net48`)
- **Revit 2026**: .NET 8.0 Windows (`net8.0-windows`)

The add-in should also work with newer Revit versions as long as the API remains compatible.

## Installation

1. Build the solution (`SmartTags.sln`) with Visual Studio or the .NET CLI (`dotnet build SmartTags.sln`)
2. Copy the appropriate build output:
   - For Revit 2024: Copy from `bin\Debug\net48\` to `%APPDATA%\Autodesk\Revit\Addins\2024`
   - For Revit 2026: Copy from `bin\Debug\net8.0-windows\` to `%APPDATA%\Autodesk\Revit\Addins\2026`
3. Create an `.addin` manifest that loads `SmartTags.dll` and place it in the same addins folder
4. Launch Revit; the SmartTags ribbon command opens the custom placement window
5. Configure collision detection settings in the "Collision avoidance" section:
   - Enable/disable collision avoidance
   - Set gap buffer between tags and obstacles (default: 1mm)
   - Configure the minimum offset: the smallest distance from the anchor point to the tag when the leader length is 0 (default: 300mm). With a small value the tag goes right next to the element, 0.6 mm from it on paper
6. Use the `Tag all`/`Tag selected` buttons (or `Select` for Active Selection) to place tags according to your saved settings

## Learning From Existing Tags

Turn on `Learn from existing tags`. The settings make way for a list of the element types in the active view that have examples in the project, with their tag types and how many are still without a tag. Tick the ones to tag and press `Tag all`, or use `Tag selected` or `Select` for single elements.

- **What is copied**: tag type, side, distance on paper, orientation and rotation, leader with its bend. An element with several tags, such as an address and a height, gets all of them
- **Where examples come from**: views with the same view template as the active one come first, because they show the same system on other floors. Without an example there, views of the same kind and then all views are used
- **What the place depends on**: SmartTags finds out from the examples whether tags follow the view (always on the right), the element (always in front of it), the direction the element faces (`Left` type for elements facing left) or a Yes/No parameter of the element. Hover over a line of the list to see how many examples there are and how many of them fit
- **When the usual place is taken**: the other places the examples use are tried, then the closest free position as described below. Collision avoidance is always on and uses the gap from the settings
- **No example yet**: these types are named below the list. Tag one element by hand, the way you want it, and it moves into the list. With only one example, a `Left` or `Right` type changes sides with the element
- **Corrections count**: moved or changed tags are read again when you return to the window. Tags placed by SmartTags are examples too
- Elements that have no value for a tag that otherwise always shows one are left out and counted in the result
- With `Skip tagged` on, elements with any tag in the view are left out

Tags placed this way are normal SmartTags tags: `Normalize view` in the settings moves those of the chosen category to the current settings.

## How Collision Detection Works

Tag all, Tag selected, Active Selection and Retag place every tag in the same way:

1. **Measure**: The tag gets its type and rotation, and its size is measured without the leader. For a tag in a frame the frame counts: SmartTags opens the tag family in the background once to read it
2. **Place**: The tag goes to the chosen side, as far out as the leader length says or, without a leader length, right next to the element
3. **Check**: This position is kept when it is free
4. **Move out**: If only the tagged element is in the way, the tag moves further out on the chosen side
5. **Search**: Otherwise the opposite side and then the other two sides are tried, then the closest free position around the element. When none is free, the one that covers the least is used
6. **Track**: The place of each tag is remembered, so that the next tags stay clear of it

Something that surrounds the element over the whole search range, such as a coverage circle, is ignored because no position avoids it. A diagonal wall only blocks the strip it stands on.

## License

SmartTags is available under the MIT License. See `LICENSE` for details.
