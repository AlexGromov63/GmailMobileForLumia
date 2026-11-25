# TASK.md - Current Development Tasks

## CURRENT TASK (start here)

```
## TASK: Fix NavigationDrawer + sync project status — DONE
- [x] Rewrite src/components/NavigationDrawer.cpp as valid standalone C++:
      std::vector<std::string> menu (Inbox, Starred, Snoozed, Important,
      Sent, Drafts, Trash); UWP-style open()/close()/showMenu(); mock cout output;
      keep its GmailAPKBridge mock layer. (Fixed: line 10 `std::string[] menuItems`
      → `std::vector<std::string>` + `#include <vector>`.)
- [x] Create test.cpp at project root: instantiates NavigationDrawer,
      exercises open/close/showMenu. (Per AGENTS.md: test.cpp is for valuable
      tasks; user compiles/runs it later in Windows environment.)
- [x] Mark "Design UWP-style navigation drawer" checked below and update PROGRESS.md.
```

Acceptance: single self-contained .cpp, compiles standalone, no external deps, no cross-task dependencies.

## Roadmap

### 1. Project Setup (3/3)
- [x] Initialize Windows 10 Mobile UWP project structure (src/ tree, AGENTS/PROGRESS/TASK.md)
- [x] Configure Android APK compatibility layer (real Gmail.apk present; GmailAPKBridge mock in each component)
- [x] Set up core file organization pattern (standalone components in src/components/)

### 2. Core Interface Development (4/4)
- [x] Design UWP-style navigation drawer (src/components/NavigationDrawer.cpp)
- [x] Implement mail list view with Android-like swipe gestures (src/components/MailListView.cpp)
- [x] Create email preview pane (src/components/EmailPreviewPane.cpp)
- [x] Develop settings menu with UWP styling (src/components/SettingsMenu.cpp)

### 3. Core Functionality (0/3)
- [ ] Authentication module, mock (recreate src/core/AuthModule.cpp — file was lost)
- [ ] Email fetching system (mock, no network)
- [ ] Message composition interface

### 4. Final Assembly Preparation (0/2)
- [ ] VS Code assembly guide (recreate assembly_guide.md — file was lost)
- [ ] Component integration checklist
      Known issue: all 4 components each define `class GmailAPKBridge`.
      OK for separate compilation units; if merging files at assembly, rename per component or split TUs.

## File Inventory (verified on disk)
- Present: AGENTS.md, PROGRESS.md, TASK.md, Gmail.apk (15.8 MB, real APK),
  src/main.cpp (GmailMobileApp entry), src/components/{MailListView, EmailPreviewPane, SettingsMenu, NavigationDrawer}.cpp,
  test.cpp (current task: NavigationDrawer harness)
- Missing (recreate at their task's turn): src/core/AuthModule.cpp, project_config.md, assembly_guide.md

## Rules (AGENTS.md)
- Write fully functional code immediately; no incremental testing phases
- Each file standalone with semantic name; strict separation, no cross-task dependencies
- Edit test.cpp only for valuable tasks; final assembly via VS Code
- After each finished task: update TASK.md (check item) + PROGRESS.md
