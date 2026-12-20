declare interface IMyOrdersWebPartStrings {
  Heading: string;
  PropertyPaneDescription: string;
  ConnectionGroupName: string;
  ApiBaseUrlFieldLabel: string;
  ApiBaseUrlFieldDescription: string;
  ApiResourceFieldLabel: string;
  ApiResourceFieldDescription: string;
  TimeoutFieldLabel: string;
}

declare module 'MyOrdersWebPartStrings' {
  const strings: IMyOrdersWebPartStrings;
  export = strings;
}
