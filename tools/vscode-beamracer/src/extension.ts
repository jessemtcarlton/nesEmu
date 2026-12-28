// BeamRacer Debug for VS Code (MIT). The emulator itself speaks the Debug Adapter Protocol on 127.0.0.1 (Debug > IDE debug
// server, or BeamRacer.exe --debug-server <port>); this extension only tells VS Code where it is, and can start BeamRacer for a
// launch configuration. No telemetry, no network access beyond the local port.
import * as vscode from 'vscode';
import * as net from 'net';
import * as cp from 'child_process';

const DEFAULT_PORT = 4711;

/** True when something accepts connections on 127.0.0.1:port. */
function listening(port: number): Promise<boolean> {
    return new Promise(resolve => {
        const s = net.connect({ host: '127.0.0.1', port }, () => { s.destroy(); resolve(true); });
        s.on('error', () => resolve(false));
        s.setTimeout(500, () => { s.destroy(); resolve(false); });
    });
}

async function waitForServer(port: number, ms: number): Promise<boolean> {
    const until = Date.now() + ms;
    while (Date.now() < until) {
        if (await listening(port)) { return true; }
        await new Promise(r => setTimeout(r, 250));
    }
    return false;
}

class Factory implements vscode.DebugAdapterDescriptorFactory {
    async createDebugAdapterDescriptor(session: vscode.DebugSession): Promise<vscode.DebugAdapterDescriptor | undefined> {
        const c = session.configuration;
        const port: number = typeof c.port === 'number' ? c.port : DEFAULT_PORT;
        if (!(await listening(port))) {
            if (c.request === 'launch' && typeof c.beamracer === 'string' && c.beamracer.length > 0) {
                // BeamRacer opens the game itself when started with it; the launch request then finds it running
                const args = ['--debug-server', String(port)];
                if (typeof c.program === 'string') { args.push(c.program); }
                cp.spawn(c.beamracer, args, { detached: true, stdio: 'ignore' }).unref();
                if (!(await waitForServer(port, 15000))) {
                    vscode.window.showErrorMessage(`BeamRacer did not open its debug server on port ${port}.`);
                    return undefined;
                }
            } else {
                vscode.window.showErrorMessage(
                    `Nothing listens on 127.0.0.1:${port}. In BeamRacer, turn on Debug > IDE debug server (or start it with --debug-server ${port}).`);
                return undefined;
            }
        }
        return new vscode.DebugAdapterServer(port, '127.0.0.1');
    }
}

class Configurations implements vscode.DebugConfigurationProvider {
    resolveDebugConfiguration(_folder: vscode.WorkspaceFolder | undefined, config: vscode.DebugConfiguration): vscode.DebugConfiguration {
        if (!config.type && !config.request) {
            config.type = 'beamracer';
            config.request = 'attach';
            config.name = 'BeamRacer: attach';
            config.port = DEFAULT_PORT;
        }
        return config;
    }
}

export function activate(context: vscode.ExtensionContext): void {
    context.subscriptions.push(
        vscode.debug.registerDebugAdapterDescriptorFactory('beamracer', new Factory()),
        vscode.debug.registerDebugConfigurationProvider('beamracer', new Configurations()));
}

export function deactivate(): void { /* nothing to release */ }
