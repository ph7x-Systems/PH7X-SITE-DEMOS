declare interface IExternalApiDemoWebPartStrings {
  Heading: string;
  PropertyPaneDescription: string;
  ConnectionGroupName: string;
  SourceFieldLabel: string;
  ApiBaseUrlFieldLabel: string;
  ApiBaseUrlFieldDescription: string;
  ApiResourceFieldLabel: string;
  ApiResourceFieldDescription: string;
  BehaviourGroupName: string;
  PageSizeFieldLabel: string;
  TimeoutFieldLabel: string;
}

declare module 'ExternalApiDemoWebPartStrings' {
  const strings: IExternalApiDemoWebPartStrings;
  export = strings;
}
