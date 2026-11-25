#include <iostream>
#include <string>

// Standalone test harness for the current task: NavigationDrawer.
// Per AGENTS.md: written for a valuable task; compiled and run later
// in the Windows environment. No external dependencies, no cross-task
// dependencies — pulls in only the component under test.

#include "src/components/NavigationDrawer.cpp"

int main() {
    NavigationDrawer drawer;
    GmailAPKBridge bridge;

    bridge.initializeAPK();

    std::cout << "--- NavigationDrawer test ---" << std::endl;
    std::cout << "Initial state open? " << (drawer.isOpened() ? "true" : "false") << std::endl;

    drawer.open();
    std::cout << "After open() open? " << (drawer.isOpened() ? "true" : "false") << std::endl;

    drawer.showMenu();

    drawer.close();
    std::cout << "After close() open? " << (drawer.isOpened() ? "true" : "false") << std::endl;

    // showMenu while closed must print nothing
    drawer.showMenu();

    bridge.handleSwipeGesture();

    std::cout << "--- NavigationDrawer test done ---" << std::endl;
    return 0;
}
