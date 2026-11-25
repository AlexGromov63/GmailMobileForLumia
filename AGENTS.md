## AGENTS.md - GmailMobile Project Instructions

### Core Constraints
- **Progress tracking**: 60% (initial state: 0%) - Development proceeds without testing; finalize code and projects, then assemble with VS Code
- **Task breakdown**: Split into discrete, self-contained tasks for model context clarity (no dates)
- **Code delivery**: Write fully functional code blocks immediately; no incremental testing phases
- **Assembly workflow**: All code/components must be modular/standalone for easy final integration
- **Enviroment** write and work with code without scpecific Visual Studio Enviroment. After valuable tasks edit test.cpp file so I could test it later in Windows enviroment. But for majority of tasks just write code or needed solution.

### Critical Workflow Steps
1. **Project Structure**
   - `PROGRESS.md` to track overall progress (0%)
   - `TASK.md` for current task status tracking

2. **Development Process**
   - Write code in isolated, testable units (no integration tests during development)
   - Use UWP-style interfaces for Windows 10 Mobile (lumia 830) - mimic Android APK structure
   - Focus on Gmail.apk core functionality (no additional features)

3. **Delivery Requirements**
   - All code must be immediately usable in final build
   - No dependencies on external testing frameworks during development
   - Final assembly via VS Code (no intermediate testing phases)

4. **File Organization**
   - Use clear, semantic filenames for all code/components
   - Maintain strict separation between task files (no cross-task dependencies)

### Example Task Format
```
## TASK: [Task Title]
- [ ] Write [Specific Component] with UWP styling
- [ ] Implement [Core Feature] as standalone module
- [ ] Validate [Critical Path] without testing frameworks
```

> Note: All tasks must be self-contained and ready for final integration without prior testing.