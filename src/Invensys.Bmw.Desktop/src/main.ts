import { provideBrowserGlobalErrorListeners } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';
import { provideRouter, withHashLocation } from '@angular/router';
import { App } from './app/app';
import { routes } from './app/routes';

void bootstrapApplication(App, {
  providers: [provideBrowserGlobalErrorListeners(), provideRouter(routes, withHashLocation())],
});
